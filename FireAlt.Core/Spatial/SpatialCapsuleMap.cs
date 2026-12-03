using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Mathematics;

namespace FireAlt.Core
{
    public struct SpatialCapsuleMapConfig
    {
        /// <summary> Cell size of a level, in multiples of the largest diameter stored in it. </summary>
        public float CellScale;

        /// <summary> Lower bound for any cell size. Matters for point data, where radii give no scale. </summary>
        public float MinCellSize;

        /// <summary> 1 collapses everything into a single grid padded by the global max radius. </summary>
        public int MaxLevels;

        /// <summary> Radius bins with at most this many capsules skip the grid and are scanned linearly. </summary>
        public int LooseThreshold;

        /// <summary>
        /// A radius bin is folded into the next coarser level when that adds fewer than this many capsules per cell.
        /// Probing one more level costs about as much as testing a few extra capsules. 0 keeps every bin separate.
        /// </summary>
        public float MergeOccupancy;

        public static SpatialCapsuleMapConfig Default => new()
        {
            CellScale = 2f,
            MinCellSize = 0.01f,
            MaxLevels = SpatialCapsuleMap.MaxLevelCount,
            LooseThreshold = 16,
            MergeOccupancy = 4f,
        };
    }

    public struct SpatialCapsuleMapLevel
    {
        public float CellSize;
        public float InvCellSize;
        public float MaxRadius;
        public int2 MaxCell;
        public int Count;
    }

    internal struct SpatialCapsuleMapHeader
    {
        public float2 Origin;
        public int BucketMask;
        public int GridCount;
        public int Count;
    }

    internal struct SpatialCapsuleMapSlot
    {
        public float3 Center;
        public float Radius;
        public float HalfHeight;
    }

    /// <summary>
    /// Spatial hash for upright capsules of mixed sizes on the XZ plane: spheres swept by a half-height along the world
    /// Y axis, where a half-height of 0 is a plain sphere. Every capsule is stored once, by its center. The grid only
    /// sees the footprint, so heights cost nothing until a query tests the shape itself.
    /// Radii are binned by powers of two above the smallest radius of the build, and the populated bins become
    /// grids whose cell size and query padding come from their own contents, so large capsules never widen the
    /// search for small ones. Rebuilt from scratch on every Build; query it through
    /// <see cref="SpatialCapsuleMapEnumerators" />.
    /// </summary>
    public struct SpatialCapsuleMap : IDisposable
    {
        public const int MaxLevelCount = 16;

        internal const int CellBits = 14;
        internal const int CellLimit = (1 << CellBits) - 1;

        private NativeList<int> _starts;
        private NativeList<uint> _keys;
        private NativeList<SpatialCapsuleMapSlot> _slots;
        private NativeList<int> _indices;
        private NativeList<SpatialCapsuleMapLevel> _levels;
        private NativeReference<SpatialCapsuleMapHeader> _header;
        private NativeList<byte> _bins;
        private NativeList<int> _buckets;
        private NativeList<uint> _unsortedKeys;
        private NativeArray<SpatialCapsuleMapChunkBounds> _chunkBounds;
        private NativeArray<SpatialCapsuleMapChunkBins> _chunkBins;
        private NativeArray<int> _binLevels;
        private readonly SpatialCapsuleMapConfig _config;

        public SpatialCapsuleMap(SpatialCapsuleMapConfig config, Allocator allocator = Allocator.Persistent)
        {
            _config = config;
            _starts = new NativeList<int>(2, allocator);
            _starts.Add(0);
            _starts.Add(0);
            _keys = new NativeList<uint>(64, allocator);
            _slots = new NativeList<SpatialCapsuleMapSlot>(64, allocator);
            _indices = new NativeList<int>(64, allocator);
            _levels = new NativeList<SpatialCapsuleMapLevel>(MaxLevelCount, allocator);
            _header = new NativeReference<SpatialCapsuleMapHeader>(allocator);
            _bins = new NativeList<byte>(64, allocator);
            _buckets = new NativeList<int>(64, allocator);
            _unsortedKeys = new NativeList<uint>(64, allocator);
            _chunkBounds = new NativeArray<SpatialCapsuleMapChunkBounds>(JobsUtility.ThreadIndexCount, allocator);
            _chunkBins = new NativeArray<SpatialCapsuleMapChunkBins>(JobsUtility.ThreadIndexCount, allocator);
            _binLevels = new NativeArray<int>(MaxLevelCount, allocator);
        }

        public bool IsCreated => _starts.IsCreated;

        public SpatialCapsuleMapConfig Config => _config;

        public void Dispose()
        {
            _starts.Dispose();
            _keys.Dispose();
            _slots.Dispose();
            _indices.Dispose();
            _levels.Dispose();
            _header.Dispose();
            _bins.Dispose();
            _buckets.Dispose();
            _unsortedKeys.Dispose();
            _chunkBounds.Dispose();
            _chunkBins.Dispose();
            _binLevels.Dispose();
        }

        public JobHandle Build(NativeList<float3> positions, NativeList<float> radii, NativeList<float> halfHeights,
            JobHandle dependency)
        {
            return Build(positions.AsDeferredJobArray(), radii.AsDeferredJobArray(), halfHeights.AsDeferredJobArray(),
                dependency);
        }

        /// <summary>
        /// Builds one upright capsule per position. A half-height of 0 is a plain sphere. Deferred arrays are supported,
        /// and the inputs are only read while the jobs run.
        /// </summary>
        public JobHandle Build(NativeArray<float3> positions, NativeArray<float> radii, NativeArray<float> halfHeights,
            JobHandle dependency)
        {
            var chunks = math.clamp(JobsUtility.JobWorkerCount, 1, _chunkBounds.Length);
            dependency = new SpatialCapsuleMapPrepareJob
            {
                Positions = positions,
                Keys = _keys,
                Slots = _slots,
                Indices = _indices,
                Bins = _bins,
                Buckets = _buckets,
                UnsortedKeys = _unsortedKeys,
            }.Schedule(dependency);
            dependency = new SpatialCapsuleMapBoundsJob
            {
                Positions = positions,
                Radii = radii,
                ChunkBounds = _chunkBounds,
                Chunks = chunks,
            }.ScheduleParallel(chunks, 1, dependency);
            dependency = new SpatialCapsuleMapBinJob
            {
                Radii = radii,
                ChunkBounds = _chunkBounds,
                Bins = _bins.AsDeferredJobArray(),
                ChunkBins = _chunkBins,
                Chunks = chunks,
                MaxLevels = math.clamp(_config.MaxLevels, 1, MaxLevelCount),
            }.ScheduleParallel(chunks, 1, dependency);
            dependency = new SpatialCapsuleMapLevelsJob
            {
                Positions = positions,
                ChunkBounds = _chunkBounds,
                ChunkBins = _chunkBins,
                Starts = _starts,
                Levels = _levels,
                BinLevels = _binLevels,
                Header = _header,
                Config = _config,
                Chunks = chunks,
            }.Schedule(dependency);
            dependency = new SpatialCapsuleMapKeyJob
            {
                Positions = positions,
                Bins = _bins.AsDeferredJobArray(),
                Levels = _levels.AsDeferredJobArray(),
                BinLevels = _binLevels,
                Header = _header,
                Buckets = _buckets.AsDeferredJobArray(),
                UnsortedKeys = _unsortedKeys.AsDeferredJobArray(),
                Chunks = chunks,
            }.ScheduleParallel(chunks, 1, dependency);
            return new SpatialCapsuleMapPlaceJob
            {
                Positions = positions,
                Radii = radii,
                HalfHeights = halfHeights,
                Buckets = _buckets.AsDeferredJobArray(),
                UnsortedKeys = _unsortedKeys.AsDeferredJobArray(),
                Header = _header,
                Starts = _starts.AsDeferredJobArray(),
                Keys = _keys.AsDeferredJobArray(),
                Slots = _slots.AsDeferredJobArray(),
                Indices = _indices.AsDeferredJobArray(),
            }.Schedule(dependency);
        }

        public ReadOnly AsReadOnly()
        {
            return new ReadOnly
            {
                Starts = _starts,
                Keys = _keys,
                Slots = _slots,
                Indices = _indices,
                Levels = _levels,
                Header = _header,
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint Key(int level, int2 cell)
        {
            return ((uint)level << (CellBits * 2)) | ((uint)cell.y << CellBits) | (uint)cell.x;
        }

        // X is added unhashed so that neighbouring cells of a row land in neighbouring buckets.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int Bucket(int level, int2 cell, int mask)
        {
            return (int)(((uint)cell.x + (uint)cell.y * 0x9E3779B1u + (uint)level * 0x85EBCA6Bu) & (uint)mask);
        }

        public struct ReadOnly
        {
            [ReadOnly] internal NativeList<int> Starts;
            [ReadOnly] internal NativeList<uint> Keys;
            [ReadOnly] internal NativeList<SpatialCapsuleMapSlot> Slots;
            [ReadOnly] internal NativeList<int> Indices;
            [ReadOnly] internal NativeList<SpatialCapsuleMapLevel> Levels;
            [ReadOnly] internal NativeReference<SpatialCapsuleMapHeader> Header;

            public int Count => Header.Value.Count;

            /// <summary> Number of grid levels the last build produced. </summary>
            public int LevelCount => Levels.Length;

            /// <summary> Capsules kept outside the grids because their radius bin was too sparse. </summary>
            public int LooseCount => Header.Value.Count - Header.Value.GridCount;

            public SpatialCapsuleMapLevel GetLevel(int index) => Levels[index];
        }
    }
}
