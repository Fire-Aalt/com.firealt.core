using FireAlt.Core.Groups;
using FireAlt.Core.Utility;
using Unity.Collections;
using Unity.Entities;
using UnityEngine.Profiling;
using System.Diagnostics.CodeAnalysis;

namespace FireAlt.Core
{
    [RequireMatchingQueriesForUpdate]
    [WorldSystemFilter(WorldSystemFilterFlags.Editor | WorldSystemFilterFlags.Default)]
    [UpdateInGroup(typeof(BeforeTransformSystemGroup))]
    public partial class SyncHybridEntityManagedSystem : SystemBase
    {
        private int _entityVersion;

        protected override void OnCreate()
        {
            EntityManager.CreateSingleton(new SyncTransformToEntityContainer(8, Allocator.Persistent));
        }

        protected override void OnDestroy()
        {
            SystemAPI.GetSingleton<SyncTransformToEntityContainer>().Dispose();
            // Entities 7 carries the Editor World's entities into the Play Mode world.
            EntityManager.RemoveComponent<SyncTransformToEntity>(SystemAPI.QueryBuilder().WithAll<SyncTransformToEntity>()
                .WithOptions(EntityQueryOptions.IncludeDisabledEntities | EntityQueryOptions.IncludePrefab).Build());
            EntityManager.DestroyEntity(SystemAPI.GetSingletonEntity<SyncTransformToEntityContainer>());
        }

        [SuppressMessage("FireAlt.Analyzers", "FA1001", Justification = "Init logic which is rare")]
        [SuppressMessage("FireAlt.Analyzers", "FA1002", Justification = "Init logic which is rare")]
        protected override void OnUpdate()
        {
            var singleton = SystemAPI.GetSingletonRW<SyncTransformToEntityContainer>().ValueRW;

            Profiler.BeginSample("Initialize New Entities");
            var initializeQuery = SystemAPI.QueryBuilder().WithAll<HybridEntitySync>()
                .WithAbsent<SyncTransformToEntity>().Build();
            if (!BurstUtils.IsEmpty(ref initializeQuery))
            {
                var initEcb = new EntityCommandBuffer(Allocator.Temp);

                foreach (var (link, self) in SystemAPI.Query<RefRO<HybridEntitySync>>()
                             .WithNone<SyncTransformToEntity>()
                             .WithEntityAccess()
                             .WithOptions(EntityQueryOptions.IncludeDisabledEntities | EntityQueryOptions.IncludePrefab))
                {
                    var monoBehaviour = link.ValueRO.MonoBehaviour.Value;
                    if (monoBehaviour == null)
                    {
                        ReleaseOrphan(initEcb, self, link.ValueRO.DestroyWithOwner);
                        continue;
                    }

                    initEcb.AddComponent(self, new SyncTransformToEntity
                    {
                        TransformId = singleton.ReusableTransformAccessArray.AddTransformHandle(
                            monoBehaviour.transformHandle, self)
                    });
                }

                initEcb.Playback(EntityManager);
            }
            Profiler.EndSample();

            Profiler.BeginSample("SetEnabled");
            var ecb = new EntityCommandBuffer(Allocator.Temp);

            // Their owners release them. Only a world that inherited entities can hold some without an owner.
            int entityVersion = EntityManager.GetComponentOrderVersion<HybridEntitySync>();
            if (_entityVersion != entityVersion)
            {
                _entityVersion = entityVersion;
                foreach (var (link, self) in SystemAPI.Query<RefRO<HybridEntitySync>>()
                             .WithAll<HybridEntityReleasedOnDisable>()
                             .WithEntityAccess()
                             .WithOptions(EntityQueryOptions.IncludeDisabledEntities))
                {
                    if (link.ValueRO.MonoBehaviour.Value == null)
                    {
                        ReleaseOrphan(ecb, self, link.ValueRO.DestroyWithOwner);
                    }
                }
            }

            foreach (var (link, self) in SystemAPI.Query<RefRO<HybridEntitySync>>()
                         .WithNone<HybridEntityReleasedOnDisable>()
                         .WithEntityAccess()
                         .WithOptions(EntityQueryOptions.IncludeDisabledEntities))
            {
                var monoBehaviour = link.ValueRO.MonoBehaviour.Value;
                if (monoBehaviour == null)
                {
                    ReleaseOrphan(ecb, self, link.ValueRO.DestroyWithOwner);
                    continue;
                }

                var enabled = HybridEntityUtils.IsEntityEnabled(monoBehaviour);
                if (enabled != EntityManager.IsEnabled(self))
                {
                    ecb.SetEnabled(self, enabled);
                }
            }

            if (!ecb.IsEmpty)
            {
                ecb.Playback(EntityManager);
            }
            Profiler.EndSample();
        }

        private static void ReleaseOrphan(EntityCommandBuffer ecb, Entity entity, bool destroy)
        {
            if (destroy)
            {
                ecb.DestroyEntity(entity);
            }
            else
            {
                ecb.RemoveComponent<HybridEntitySync>(entity);
            }
        }
    }
}
