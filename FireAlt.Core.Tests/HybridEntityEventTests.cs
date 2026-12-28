using FireAlt.Core.Editor;
using FireAlt.Core.Testing;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FireAlt.Core.Tests
{
    /// <summary>The hybrid entity systems only do work after a change. These tests make each change they have to notice.</summary>
    public class HybridEntityEventTests
    {
        private World _world;
        private InjectionWorldScope _scope;
        private GameObject _gameObject;
        private HybridEntitySyncTestBehaviour _behaviour;
        private HybridEntityOwner _owner;
        private int _builds;

        [SetUp]
        public void SetUp()
        {
            _world = new World(nameof(HybridEntityEventTests));
            _scope = new InjectionWorldScope(_world);
            _gameObject = new GameObject("Owner", typeof(HybridEntitySyncTestBehaviour));
            _behaviour = _gameObject.GetComponent<HybridEntitySyncTestBehaviour>();
            _owner = default;
            _builds = 0;
        }

        [TearDown]
        public void TearDown()
        {
            _owner.Release();
            Object.DestroyImmediate(_gameObject);
            _scope.Dispose();
            _world.Dispose();
        }

        [Test]
        public void DestroyedEntity_IsRecreatedOnce([Values(true)] bool releasedOnDisable)
        {
            var system = _world.GetOrCreateSystemManaged<HybridEntityOwnerSystem>();
            _owner.Ensure(_behaviour, Build, releasedOnDisable);
            system.Update();
            system.Update();
            Assert.That(_builds, Is.EqualTo(1));

            _world.EntityManager.DestroyEntity(_owner.Entity);
            system.Update();
            system.Update();

            Assert.That(_builds, Is.EqualTo(2));
            Assert.That(_world.EntityManager.Exists(_owner.Entity), Is.True);
        }

        [Test]
        public void EntityWithoutOwner_IsDestroyedInTheWorldThatInheritsIt()
        {
            EntityManager entityManager = _world.EntityManager;
            Entity inherited = entityManager.CreateEntity();
            entityManager.AddComponentData(inherited, new HybridEntitySync(_behaviour, true));
            entityManager.AddComponent<HybridEntityReleasedOnDisable>(inherited);
            Object.DestroyImmediate(_gameObject);

            _world.GetOrCreateSystemManaged<SyncHybridEntityManagedSystem>().Update();

            Assert.That(entityManager.Exists(inherited), Is.False);
        }

        private void Build(ref EntityCommands.EntityManagerCommands commands)
        {
            _builds++;
            commands.AddComponent(new LocalToWorld { Value = float4x4.identity });
        }
    }
}
