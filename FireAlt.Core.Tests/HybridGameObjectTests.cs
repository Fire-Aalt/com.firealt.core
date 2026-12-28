using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using Hash128 = Unity.Entities.Hash128;

namespace FireAlt.Core.Tests
{
    public class HybridGameObjectTests
    {
        private World _world;
        private HybridGameObjectLifecycleSystem _lifecycle;
        private SystemHandle _sync;
        private HybridGameObject _prefab;

        [SetUp]
        public void SetUp()
        {
            _world = new World(nameof(HybridGameObjectTests));
            _lifecycle = _world.GetOrCreateSystemManaged<HybridGameObjectLifecycleSystem>();
            _sync = _world.GetOrCreateSystem<SyncHybridGameObjectTransformSystem>();
            _prefab = new GameObject("Prefab", typeof(HybridGameObject), typeof(AwakeEntityProbe))
                .GetComponent<HybridGameObject>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_world.IsCreated)
            {
                _world.Dispose();
            }

            Object.DestroyImmediate(_prefab.gameObject);
        }

        [Test]
        public void VersionChange_ReplacesInstance()
        {
            var entity = CreateEntity(float4x4.identity);
            UpdateWorld();
            var oldLink = GetLink(entity);

            var prefab = _world.EntityManager.GetComponentData<HybridGameObjectPrefab>(entity);
            prefab.Version = new Hash128(1, 2, 3, 4);
            _world.EntityManager.SetComponentData(entity, prefab);
            UpdateWorld();

            Assert.That(oldLink == null, Is.True);
            Assert.That(GetLink(entity), Is.Not.Null);
        }

        private Entity CreateEntity(float4x4 pose)
        {
            var entity = _world.EntityManager.CreateEntity();
            _world.EntityManager.AddComponentData(entity, new LocalToWorld { Value = pose });
            _world.EntityManager.AddComponentData(entity, new HybridGameObjectPrefab { Prefab = _prefab });
            return entity;
        }

        private HybridGameObject GetLink(Entity entity)
        {
            return _world.EntityManager.GetComponentData<HybridGameObjectInstance>(entity).Value.Value;
        }

        private void UpdateWorld()
        {
            _lifecycle.Update();
            _sync.Update(_world.Unmanaged);
            _world.EntityManager.CompleteAllTrackedJobs();
        }
    }

    [ExecuteAlways]
    public sealed class AwakeEntityProbe : MonoBehaviour
    {
        public Entity AwakeEntity { get; private set; }

        private void Awake()
        {
            AwakeEntity = GetComponent<HybridGameObject>().Entity;
        }
    }
}
