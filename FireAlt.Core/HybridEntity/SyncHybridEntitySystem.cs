using FireAlt.Core.Collections;
using FireAlt.Core.Groups;
using FireAlt.Core.Utility;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Profiling;
using Unity.Scripting.LifecycleManagement;
using Unity.Transforms;
using UnityEngine.Jobs;

namespace FireAlt.Core
{
    [RequireMatchingQueriesForUpdate]
    [WorldSystemFilter(WorldSystemFilterFlags.Editor | WorldSystemFilterFlags.Default)]
    [UpdateInGroup(typeof(BeforeTransformSystemGroup))]
    [UpdateAfter(typeof(SyncHybridEntityManagedSystem))]
    [NoAutoStaticsCleanup]
    public partial struct SyncHybridEntitySystem : ISystem
    {
        private static readonly ProfilerMarker CleanupMarker = new("Cleanup Old Entities");

        private static readonly ProfilerMarker SyncMarker = new("Schedule Sync Job");
        
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var singleton = SystemAPI.GetSingletonRW<SyncTransformToEntityContainer>().ValueRW;
            
            CleanupMarker.Begin();
            var cleanupQuery = SystemAPI.QueryBuilder().WithAll<SyncTransformToEntity>()
                .WithAbsent<HybridEntitySync>()
                .WithOptions(EntityQueryOptions.IncludeDisabledEntities | EntityQueryOptions.IncludePrefab)
                .Build();
            if (!cleanupQuery.IsEmpty)
            {
                foreach (var link in SystemAPI.Query<RefRO<SyncTransformToEntity>>()
                             .WithNone<HybridEntitySync>()
                             .WithOptions(EntityQueryOptions.IncludeDisabledEntities | EntityQueryOptions.IncludePrefab))
                {
                    singleton.ReusableTransformAccessArray.ReleaseTransform(link.ValueRO.TransformId);
                }
                state.EntityManager.RemoveComponent<SyncTransformToEntity>(cleanupQuery);
            }
            CleanupMarker.End();
            
            SyncMarker.Begin();
            state.Dependency = new SyncTransformsJob
            {
                Entities = singleton.ReusableTransformAccessArray.AlignedData.AsDeferredJobArray(),
                LocalToWorld = SystemAPI.GetComponentLookup<LocalToWorld>(),
                LocalTransform = SystemAPI.GetComponentLookup<LocalTransform>(),
                PostTransformMatrix = SystemAPI.GetComponentLookup<PostTransformMatrix>(),
                Parent = SystemAPI.GetComponentLookup<Parent>(true),
            }.ScheduleReadOnly(singleton.ReusableTransformAccessArray.Array, 64, state.Dependency);
            SyncMarker.End();
        }

        [BurstCompile]
        private struct SyncTransformsJob : IJobParallelForTransform
        {
            [ReadOnly]
            public NativeArray<Entity> Entities;
            
            [NativeDisableParallelForRestriction]
            public ComponentLookup<LocalToWorld> LocalToWorld;
            [NativeDisableParallelForRestriction]
            public ComponentLookup<LocalTransform> LocalTransform;
            [NativeDisableParallelForRestriction]
            public ComponentLookup<PostTransformMatrix> PostTransformMatrix;

            [ReadOnly]
            public ComponentLookup<Parent> Parent;
            
            public void Execute(int index, [ReadOnly] TransformAccess transform)
            {
                var entity = Entities[index];

                var hasLocalTransform = LocalTransform.TryGetComponent(entity, out var localTransform);
                var hasPostTransformMatrix = PostTransformMatrix.TryGetComponent(entity, out var postTransformMatrix);

                // Lookup writes bump the chunk's change version, so unchanged values are never written back.
                if (!hasLocalTransform && !hasPostTransformMatrix
                    && LocalToWorld.TryGetComponent(entity, out var localToWorld))
                {
                    float4x4 matrix = transform.localToWorldMatrix;
                    if (!localToWorld.Value.Equals(matrix))
                    {
                        LocalToWorld[entity] = new LocalToWorld { Value = matrix };
                    }
                }

                if (hasLocalTransform)
                {
                    var hasParent = Parent.HasComponent(entity);
                    var value = new LocalTransform
                    {
                        Position = hasParent ? transform.localPosition : transform.position,
                        Rotation = hasParent ? transform.localRotation : transform.rotation,
                        Scale = HybridEntityUtils.IsNonUniformScale(transform) ? 1f : transform.localScale.x,
                    };
                    if (!value.Position.Equals(localTransform.Position) || !value.Rotation.Equals(localTransform.Rotation)
                        || value.Scale != localTransform.Scale)
                    {
                        LocalTransform[entity] = value;
                    }
                }

                if (hasPostTransformMatrix)
                {
                    var scale = float4x4.Scale(transform.localScale);
                    if (!postTransformMatrix.Value.Equals(scale))
                    {
                        PostTransformMatrix[entity] = new PostTransformMatrix { Value = scale };
                    }
                }
            }
        }
    }
}
