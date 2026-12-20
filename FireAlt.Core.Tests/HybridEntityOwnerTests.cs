using FireAlt.Core.Testing;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;

namespace FireAlt.Core.Tests
{
    public class HybridEntityOwnerTests
    {
        [Test]
        public void StaticTransform_DoesNotBumpChangeVersion()
        {
            using var world = new World(nameof(StaticTransform_DoesNotBumpChangeVersion));
            var group = CreateSyncGroup(world);
            var gameObject = new GameObject("Static", typeof(HybridEntitySyncTestBehaviour));
            try
            {
                gameObject.transform.SetPositionAndRotation(new Vector3(1, 2, 3), Quaternion.Euler(10, 20, 30));
                var entityManager = world.EntityManager;
                var entity = entityManager.CreateEntity();
                entityManager.AddComponentData(entity, new LocalToWorld { Value = float4x4.identity });
                entityManager.AddComponentData(entity,
                    new HybridEntitySync(gameObject.GetComponent<HybridEntitySyncTestBehaviour>()));

                group.Update();
                entityManager.CompleteAllTrackedJobs();
                Assert.That(entityManager.GetComponentData<LocalToWorld>(entity).Position,
                    Is.EqualTo(new float3(1, 2, 3)));
                uint written = ChangeVersion(entityManager, entity);

                group.Update();
                entityManager.CompleteAllTrackedJobs();
                group.Update();
                entityManager.CompleteAllTrackedJobs();

                Assert.That(ChangeVersion(entityManager, entity), Is.EqualTo(written));

                gameObject.transform.position = new Vector3(4, 5, 6);
                group.Update();
                entityManager.CompleteAllTrackedJobs();
                Assert.That(ChangeVersion(entityManager, entity), Is.Not.EqualTo(written));
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void ScaledParent_WritesFullLocalToWorld()
        {
            using var world = new World(nameof(ScaledParent_WritesFullLocalToWorld));
            var group = CreateSyncGroup(world);
            var parent = new GameObject("Parent");
            var child = new GameObject("Child", typeof(HybridEntitySyncTestBehaviour));
            try
            {
                parent.transform.localScale = new Vector3(2, 2, 2);
                child.transform.SetParent(parent.transform, false);
                child.transform.localPosition = new Vector3(1, 0, 0);
                var entityManager = world.EntityManager;
                var entity = entityManager.CreateEntity();
                entityManager.AddComponentData(entity, new LocalToWorld { Value = float4x4.identity });
                entityManager.AddComponentData(entity, new HybridEntitySync(child.GetComponent<HybridEntitySyncTestBehaviour>()));

                group.Update();
                entityManager.CompleteAllTrackedJobs();

                float4x4 expected = child.transform.localToWorldMatrix;
                Assert.That(entityManager.GetComponentData<LocalToWorld>(entity).Value, Is.EqualTo(expected));
            }
            finally
            {
                Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public void DestroyWithOwner_DestroysEntityWhenOwnerIsGone()
        {
            using var world = new World(nameof(DestroyWithOwner_DestroysEntityWhenOwnerIsGone));
            var group = CreateSyncGroup(world);
            var owned = new GameObject("Owned", typeof(HybridEntitySyncTestBehaviour));
            var kept = new GameObject("Kept", typeof(HybridEntitySyncTestBehaviour));
            var entityManager = world.EntityManager;
            var ownedEntity = entityManager.CreateEntity(typeof(LocalToWorld));
            entityManager.AddComponentData(ownedEntity,
                new HybridEntitySync(owned.GetComponent<HybridEntitySyncTestBehaviour>(), true));
            var keptEntity = entityManager.CreateEntity(typeof(LocalToWorld));
            entityManager.AddComponentData(keptEntity, new HybridEntitySync(kept.GetComponent<HybridEntitySyncTestBehaviour>()));

            group.Update();
            entityManager.CompleteAllTrackedJobs();
            Object.DestroyImmediate(owned);
            Object.DestroyImmediate(kept);
            group.Update();
            entityManager.CompleteAllTrackedJobs();
            group.Update();
            entityManager.CompleteAllTrackedJobs();

            Assert.That(entityManager.Exists(ownedEntity), Is.False);
            Assert.That(entityManager.Exists(keptEntity), Is.True);
            Assert.That(entityManager.HasComponent<HybridEntitySync>(keptEntity), Is.False);
        }

        [Test]
        public void Owner_RecreatesEntityAfterWorldIsRecreated()
        {
            var gameObject = new GameObject("Owner", typeof(HybridEntitySyncTestBehaviour));
            var behaviour = gameObject.GetComponent<HybridEntitySyncTestBehaviour>();
            var owner = new HybridEntityOwner();
            World first = null;
            World second = null;
            int builds = 0;
            try
            {
                first = new World("Owner First");
                using (new InjectionWorldScope(first))
                {
                    owner.Ensure(behaviour, Build);
                    Entity firstEntity = owner.Entity;
                    Assert.That(owner.World, Is.EqualTo(first));
                    Assert.That(first.EntityManager.HasComponent<LocalToWorld>(firstEntity), Is.True);
                    Assert.That(first.EntityManager.GetComponentData<HybridEntitySync>(firstEntity).DestroyWithOwner, Is.True);
                }

                first.Dispose();
                Assert.That(owner.Entity, Is.EqualTo(Entity.Null));

                second = new World("Owner Second");
                using (new InjectionWorldScope(second))
                {
                    second.GetOrCreateSystemManaged<HybridEntityOwnerSystem>().Update();

                    Assert.That(owner.World, Is.EqualTo(second));
                    Assert.That(second.EntityManager.Exists(owner.Entity), Is.True);
                    Assert.That(builds, Is.EqualTo(2));

                    Entity entity = owner.Entity;
                    owner.Release();
                    Assert.That(second.EntityManager.Exists(entity), Is.False);
                    Assert.That(owner.IsRegistered, Is.False);
                }
            }
            finally
            {
                owner.Release();
                if (first is { IsCreated: true })
                {
                    first.Dispose();
                }

                if (second is { IsCreated: true })
                {
                    second.Dispose();
                }

                Object.DestroyImmediate(gameObject);
            }

            void Build(ref EntityCommands.EntityManagerCommands commands)
            {
                builds++;
                commands.AddComponent(new LocalToWorld { Value = float4x4.identity });
            }
        }

        private static ComponentSystemGroup CreateSyncGroup(World world)
        {
            var group = world.GetOrCreateSystemManaged<SimulationSystemGroup>();
            group.AddSystemToUpdateList(world.GetOrCreateSystemManaged<SyncHybridEntityManagedSystem>());
            group.AddSystemToUpdateList(world.GetOrCreateSystem<SyncHybridEntitySystem>());
            group.SortSystems();
            return group;
        }

        private static uint ChangeVersion(EntityManager entityManager, Entity entity)
        {
            var handle = entityManager.GetComponentTypeHandle<LocalToWorld>(true);
            return entityManager.GetChunk(entity).GetChangeVersion(ref handle);
        }
    }
}
