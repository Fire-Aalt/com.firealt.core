using System;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;

namespace FireAlt.Core
{
    /// <summary> Upright capsule an entity occupies in a <see cref="EntitySpatialCapsuleMap" />, in its local space. </summary>
    public struct SpatialCapsuleShape : IComponentData
    {
        public float3 Center;
        public float Radius;

        /// <summary>
        /// How far the capsule reaches up and down the world Y axis from its center, whatever the entity's rotation.
        /// Scaled like the radius. 0 for a sphere.
        /// </summary>
        public float HalfHeight;
    }

    /// <summary> A <see cref="SpatialCapsuleMap" /> plus the entities, centers, radii and half-heights it was built from. </summary>
    public struct EntitySpatialCapsuleMap : IDisposable
    {
        public SpatialCapsuleMap Spatial;
        public NativeList<float3> Positions;
        public NativeList<float> Radii;
        public NativeList<float> HalfHeights;
        public NativeList<Entity> Entities;

        public EntitySpatialCapsuleMap(SpatialCapsuleMapConfig config, Allocator allocator = Allocator.Persistent)
        {
            Spatial = new SpatialCapsuleMap(config, allocator);
            Positions = new NativeList<float3>(64, allocator);
            Radii = new NativeList<float>(64, allocator);
            HalfHeights = new NativeList<float>(64, allocator);
            Entities = new NativeList<Entity>(64, allocator);
        }

        public bool IsCreated => Spatial.IsCreated;

        public void Dispose()
        {
            Spatial.Dispose();
            Positions.Dispose();
            Radii.Dispose();
            HalfHeights.Dispose();
            Entities.Dispose();
        }

        public ReadOnly AsReadOnly()
        {
            return new ReadOnly
            {
                Spatial = Spatial.AsReadOnly(),
                Entities = Entities,
            };
        }

        public struct ReadOnly
        {
            public SpatialCapsuleMap.ReadOnly Spatial;
            [ReadOnly] public NativeList<Entity> Entities;

            public int Count => Spatial.Count;
        }
    }

    /// <summary>
    /// Fills an <see cref="EntitySpatialCapsuleMap" /> from every entity of a query that has
    /// <see cref="LocalTransform" /> and <see cref="SpatialCapsuleShape" />. Indices follow the query order, so data
    /// gathered with EntityIndexInQuery over the same query lines up with the map.
    /// </summary>
    public struct EntitySpatialCapsuleMapBuilder
    {
        private EntityQuery _query;
        private ComponentTypeHandle<LocalTransform> _transformHandle;
        private ComponentTypeHandle<SpatialCapsuleShape> _shapeHandle;
        private EntityTypeHandle _entityHandle;

        public EntitySpatialCapsuleMapBuilder(ref SystemState state, EntityQuery query)
        {
            _query = query;
            _transformHandle = state.GetComponentTypeHandle<LocalTransform>(true);
            _shapeHandle = state.GetComponentTypeHandle<SpatialCapsuleShape>(true);
            _entityHandle = state.GetEntityTypeHandle();
        }

        public JobHandle GatherAndBuild(ref SystemState state, ref EntitySpatialCapsuleMap map, JobHandle dependency)
        {
            _transformHandle.Update(ref state);
            _shapeHandle.Update(ref state);
            _entityHandle.Update(ref state);

            var count = _query.CalculateEntityCount();
            map.Positions.ResizeUninitialized(count);
            map.Radii.ResizeUninitialized(count);
            map.HalfHeights.ResizeUninitialized(count);
            map.Entities.ResizeUninitialized(count);

            var firstEntityIndices = _query.CalculateBaseEntityIndexArrayAsync(state.WorldUpdateAllocator,
                dependency, out var indicesDependency);
            dependency = new GatherJob
            {
                TransformHandle = _transformHandle,
                ShapeHandle = _shapeHandle,
                EntityHandle = _entityHandle,
                FirstEntityIndices = firstEntityIndices,
                Positions = map.Positions.AsArray(),
                Radii = map.Radii.AsArray(),
                HalfHeights = map.HalfHeights.AsArray(),
                Entities = map.Entities.AsArray(),
            }.ScheduleParallel(_query, indicesDependency);

            return map.Spatial.Build(map.Positions.AsArray(), map.Radii.AsArray(), map.HalfHeights.AsArray(),
                dependency);
        }

        [BurstCompile]
        private struct GatherJob : IJobChunk
        {
            [ReadOnly] public ComponentTypeHandle<LocalTransform> TransformHandle;
            [ReadOnly] public ComponentTypeHandle<SpatialCapsuleShape> ShapeHandle;
            [ReadOnly] public EntityTypeHandle EntityHandle;
            [ReadOnly] public NativeArray<int> FirstEntityIndices;
            [NativeDisableParallelForRestriction] public NativeArray<float3> Positions;
            [NativeDisableParallelForRestriction] public NativeArray<float> Radii;
            [NativeDisableParallelForRestriction] public NativeArray<float> HalfHeights;
            [NativeDisableParallelForRestriction] public NativeArray<Entity> Entities;

            public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask,
                in v128 chunkEnabledMask)
            {
                var transforms = chunk.GetNativeArray(ref TransformHandle);
                var shapes = chunk.GetNativeArray(ref ShapeHandle);
                var entities = chunk.GetNativeArray(EntityHandle);
                var index = FirstEntityIndices[unfilteredChunkIndex];
                var enumerator = new ChunkEntityEnumerator(useEnabledMask, chunkEnabledMask, chunk.Count);
                while (enumerator.NextEntityIndex(out var i))
                {
                    var transform = transforms[i];
                    var shape = shapes[i];
                    Positions[index] = transform.TransformPoint(shape.Center);
                    Radii[index] = shape.Radius * transform.Scale;
                    HalfHeights[index] = shape.HalfHeight * transform.Scale;
                    Entities[index] = entities[i];
                    index++;
                }
            }
        }
    }
}
