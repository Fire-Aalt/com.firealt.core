using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace FireAlt.Core
{
    internal struct SpatialCapsuleMapChunkBounds
    {
        public float MinRadius;
        public float2 BoundsMin;
        public float2 BoundsMax;
    }

    internal unsafe struct SpatialCapsuleMapChunkBins
    {
        public fixed int Counts[SpatialCapsuleMap.MaxLevelCount];
        public fixed float MaxRadius[SpatialCapsuleMap.MaxLevelCount];
    }

    internal static class SpatialCapsuleMapChunks
    {
        private const int MIN_CHUNK_SIZE = 4096;

        // Small inputs are not worth spreading over every worker; the surplus chunks get an empty range.
        public static void Range(int index, int scheduledChunks, int count, out int start, out int end)
        {
            var chunks = Count(scheduledChunks, count);
            if (index >= chunks)
            {
                start = 0;
                end = 0;
                return;
            }

            start = (int)((long)index * count / chunks);
            end = (int)((long)(index + 1) * count / chunks);
        }

        public static int Count(int scheduledChunks, int count)
        {
            return math.clamp(count / MIN_CHUNK_SIZE, 1, scheduledChunks);
        }
    }

    [BurstCompile]
    internal struct SpatialCapsuleMapPrepareJob : IJob
    {
        [ReadOnly] public NativeArray<float3> Positions;
        public NativeList<uint> Keys;
        public NativeList<SpatialCapsuleMapSlot> Slots;
        public NativeList<int> Indices;
        public NativeList<byte> Bins;
        public NativeList<int> Buckets;
        public NativeList<uint> UnsortedKeys;

        public void Execute()
        {
            var count = Positions.Length;
            Keys.ResizeUninitialized(count);
            Slots.ResizeUninitialized(count);
            Indices.ResizeUninitialized(count);
            Bins.ResizeUninitialized(count);
            Buckets.ResizeUninitialized(count);
            UnsortedKeys.ResizeUninitialized(count);
        }
    }

    [BurstCompile]
    internal struct SpatialCapsuleMapBoundsJob : IJobFor
    {
        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float> Radii;
        [NativeDisableParallelForRestriction] public NativeArray<SpatialCapsuleMapChunkBounds> ChunkBounds;
        public int Chunks;

        public void Execute(int index)
        {
            SpatialCapsuleMapChunks.Range(index, Chunks, Positions.Length, out var start, out var end);
            var stats = new SpatialCapsuleMapChunkBounds
            {
                MinRadius = float.MaxValue,
                BoundsMin = float.MaxValue,
                BoundsMax = float.MinValue,
            };
            for (var i = start; i < end; i++)
            {
                var position = Positions[i].xz;
                stats.MinRadius = math.min(stats.MinRadius, Radii[i]);
                stats.BoundsMin = math.min(stats.BoundsMin, position);
                stats.BoundsMax = math.max(stats.BoundsMax, position);
            }

            ChunkBounds[index] = stats;
        }
    }

    [BurstCompile]
    internal unsafe struct SpatialCapsuleMapBinJob : IJobFor
    {
        public const float MIN_BASE_RADIUS = 1e-6f;

        [ReadOnly] public NativeArray<float> Radii;
        [ReadOnly] public NativeArray<SpatialCapsuleMapChunkBounds> ChunkBounds;
        [NativeDisableParallelForRestriction] public NativeArray<byte> Bins;
        [NativeDisableParallelForRestriction] public NativeArray<SpatialCapsuleMapChunkBins> ChunkBins;
        public int Chunks;
        public int MaxLevels;

        public void Execute(int index)
        {
            var count = Radii.Length;
            SpatialCapsuleMapChunks.Range(index, Chunks, count, out var start, out var end);
            var inverseBase = InverseBaseRadius(ChunkBounds, SpatialCapsuleMapChunks.Count(Chunks, count));
            var stats = default(SpatialCapsuleMapChunkBins);
            for (var i = start; i < end; i++)
            {
                // Bin = exponent of radius / smallest radius, so one bin spans a factor of two.
                var radius = math.max(Radii[i], 0f);
                var ratio = radius * inverseBase;
                var bin = ratio < 2f ? 0 : math.min(MaxLevels - 1, (int)(math.asuint(ratio) >> 23) - 127);
                Bins[i] = (byte)bin;
                stats.Counts[bin]++;
                stats.MaxRadius[bin] = math.max(stats.MaxRadius[bin], radius);
            }

            ChunkBins[index] = stats;
        }

        public static float InverseBaseRadius(NativeArray<SpatialCapsuleMapChunkBounds> chunkBounds, int chunks)
        {
            var minRadius = float.MaxValue;
            for (var i = 0; i < chunks; i++)
            {
                minRadius = math.min(minRadius, chunkBounds[i].MinRadius);
            }

            return 1f / math.max(minRadius, MIN_BASE_RADIUS);
        }
    }

    [BurstCompile]
    internal unsafe struct SpatialCapsuleMapLevelsJob : IJob
    {
        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<SpatialCapsuleMapChunkBounds> ChunkBounds;
        [ReadOnly] public NativeArray<SpatialCapsuleMapChunkBins> ChunkBins;
        public NativeList<int> Starts;
        public NativeList<SpatialCapsuleMapLevel> Levels;
        public NativeArray<int> BinLevels;
        public NativeReference<SpatialCapsuleMapHeader> Header;
        public SpatialCapsuleMapConfig Config;
        public int Chunks;

        public void Execute()
        {
            var count = Positions.Length;
            Levels.Clear();
            if (count == 0)
            {
                Starts.ResizeUninitialized(2);
                Starts[0] = 0;
                Starts[1] = 0;
                Header.Value = default;
                return;
            }

            var chunks = SpatialCapsuleMapChunks.Count(Chunks, count);
            var boundsMin = new float2(float.MaxValue);
            var boundsMax = new float2(float.MinValue);
            var binCounts = new NativeArray<int>(SpatialCapsuleMap.MaxLevelCount, Allocator.Temp);
            var binMaxRadius = new NativeArray<float>(SpatialCapsuleMap.MaxLevelCount, Allocator.Temp);
            for (var i = 0; i < chunks; i++)
            {
                boundsMin = math.min(boundsMin, ChunkBounds[i].BoundsMin);
                boundsMax = math.max(boundsMax, ChunkBounds[i].BoundsMax);
                var bins = ChunkBins[i];
                for (var bin = 0; bin < SpatialCapsuleMap.MaxLevelCount; bin++)
                {
                    binCounts[bin] += bins.Counts[bin];
                    binMaxRadius[bin] = math.max(binMaxRadius[bin], bins.MaxRadius[bin]);
                }
            }

            var extent = boundsMax - boundsMin;
            var minCellForExtent = math.max(math.cmax(extent) / (SpatialCapsuleMap.CellLimit - 1),
                SpatialCapsuleMapBinJob.MIN_BASE_RADIUS);

            // Coarsest bin first: a finer bin either joins the level above it, stays loose, or opens its own level.
            var binOwners = new NativeArray<int>(SpatialCapsuleMap.MaxLevelCount, Allocator.Temp);
            var ownerCounts = new NativeArray<int>(SpatialCapsuleMap.MaxLevelCount, Allocator.Temp);
            var owner = -1;
            for (var bin = SpatialCapsuleMap.MaxLevelCount - 1; bin >= 0; bin--)
            {
                binOwners[bin] = -1;
                if (binCounts[bin] == 0)
                {
                    continue;
                }

                if (owner >= 0)
                {
                    var cellSize = CellSize(binMaxRadius[bin], minCellForExtent);
                    var ownerCellSize = CellSize(binMaxRadius[owner], minCellForExtent);
                    var area = math.max(extent.x, ownerCellSize) * math.max(extent.y, ownerCellSize);
                    var addedPerCell = binCounts[bin] * (ownerCellSize * ownerCellSize - cellSize * cellSize) / area;
                    if (addedPerCell < Config.MergeOccupancy)
                    {
                        binOwners[owner] = owner;
                        binOwners[bin] = owner;
                        ownerCounts[owner] += binCounts[bin];
                        continue;
                    }
                }

                // A sparse bin only becomes a level if a finer bin joins it; otherwise it stays loose.
                owner = bin;
                ownerCounts[bin] = binCounts[bin];
                if (binCounts[bin] > Config.LooseThreshold)
                {
                    binOwners[bin] = bin;
                }
            }

            var gridCount = 0;
            for (var bin = 0; bin < SpatialCapsuleMap.MaxLevelCount; bin++)
            {
                if (binOwners[bin] != bin)
                {
                    continue;
                }

                var cellSize = CellSize(binMaxRadius[bin], minCellForExtent);
                var inverseCellSize = 1f / cellSize;
                BinLevels[bin] = Levels.Length;
                Levels.Add(new SpatialCapsuleMapLevel
                {
                    CellSize = cellSize,
                    InvCellSize = inverseCellSize,
                    MaxRadius = binMaxRadius[bin],
                    MaxCell = math.min((int2)math.floor(extent * inverseCellSize), SpatialCapsuleMap.CellLimit),
                    Count = ownerCounts[bin],
                });
                gridCount += ownerCounts[bin];
            }

            for (var bin = 0; bin < SpatialCapsuleMap.MaxLevelCount; bin++)
            {
                if (binOwners[bin] != bin)
                {
                    BinLevels[bin] = binOwners[bin] < 0 ? -1 : BinLevels[binOwners[bin]];
                }
            }

            var bucketCount = math.ceilpow2(math.max(gridCount, 1));
            Starts.ResizeUninitialized(bucketCount + 1);
            Header.Value = new SpatialCapsuleMapHeader
            {
                Origin = boundsMin,
                BucketMask = bucketCount - 1,
                GridCount = gridCount,
                Count = count,
            };
        }

        private float CellSize(float maxRadius, float minCellForExtent)
        {
            return math.max(math.max(Config.CellScale * 2f * maxRadius, Config.MinCellSize), minCellForExtent);
        }
    }

    [BurstCompile]
    internal struct SpatialCapsuleMapKeyJob : IJobFor
    {
        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<byte> Bins;
        [ReadOnly] public NativeArray<SpatialCapsuleMapLevel> Levels;
        [ReadOnly] public NativeArray<int> BinLevels;
        [ReadOnly] public NativeReference<SpatialCapsuleMapHeader> Header;
        [NativeDisableParallelForRestriction] public NativeArray<int> Buckets;
        [NativeDisableParallelForRestriction] public NativeArray<uint> UnsortedKeys;
        public int Chunks;

        public void Execute(int index)
        {
            SpatialCapsuleMapChunks.Range(index, Chunks, Positions.Length, out var start, out var end);
            var header = Header.Value;
            for (var i = start; i < end; i++)
            {
                var levelIndex = BinLevels[Bins[i]];
                if (levelIndex < 0)
                {
                    Buckets[i] = -1;
                    continue;
                }

                var level = Levels[levelIndex];
                var cell = (int2)math.floor((Positions[i].xz - header.Origin) * level.InvCellSize);
                cell = math.clamp(cell, 0, level.MaxCell);
                Buckets[i] = SpatialCapsuleMap.Bucket(levelIndex, cell, header.BucketMask);
                UnsortedKeys[i] = SpatialCapsuleMap.Key(levelIndex, cell);
            }
        }
    }

    /// <summary> Counting sort by bucket, so the capsules of one cell end up next to each other. </summary>
    [BurstCompile]
    internal struct SpatialCapsuleMapPlaceJob : IJob
    {
        [ReadOnly] public NativeArray<float3> Positions;
        [ReadOnly] public NativeArray<float> Radii;
        [ReadOnly] public NativeArray<float> HalfHeights;
        [ReadOnly] public NativeArray<int> Buckets;
        [ReadOnly] public NativeArray<uint> UnsortedKeys;
        [ReadOnly] public NativeReference<SpatialCapsuleMapHeader> Header;
        public NativeArray<int> Starts;
        public NativeArray<uint> Keys;
        public NativeArray<SpatialCapsuleMapSlot> Slots;
        public NativeArray<int> Indices;

        public void Execute()
        {
            var count = Positions.Length;
            if (count == 0)
            {
                return;
            }

            var bucketCount = Starts.Length - 1;
            for (var i = 0; i <= bucketCount; i++)
            {
                Starts[i] = 0;
            }

            for (var i = 0; i < count; i++)
            {
                var bucket = Buckets[i];
                if (bucket >= 0)
                {
                    Starts[bucket + 1]++;
                }
            }

            for (var i = 1; i <= bucketCount; i++)
            {
                Starts[i] += Starts[i - 1];
            }

            var cursors = new NativeArray<int>(bucketCount, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            NativeArray<int>.Copy(Starts, cursors, bucketCount);
            var looseCursor = Header.Value.GridCount;
            for (var i = 0; i < count; i++)
            {
                var bucket = Buckets[i];
                int slot;
                if (bucket < 0)
                {
                    slot = looseCursor++;
                    Keys[slot] = 0;
                }
                else
                {
                    slot = cursors[bucket]++;
                    Keys[slot] = UnsortedKeys[i];
                }

                Slots[slot] = new SpatialCapsuleMapSlot
                {
                    Center = Positions[i],
                    Radius = math.max(Radii[i], 0f),
                    HalfHeight = math.max(HalfHeights[i], 0f),
                };
                Indices[slot] = i;
            }
        }
    }
}
