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
        public void DestroyedEntity_IsRecreatedOnce([Values] bool releasedOnDisable)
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
        public void OwnerOfAnotherWorld_MovesToTheDefaultWorld()
        {
            var system = _world.GetOrCreateSystemManaged<HybridEntityOwnerSystem>();
            system.Update();
            using var other = new World("Other");
            using (new InjectionWorldScope(other))
            {
                _owner.Ensure(_behaviour, Build, true);
                Assert.That(_owner.World, Is.EqualTo(other));
            }

            system.Update();

            Assert.That(_owner.World, Is.EqualTo(_world));
            Assert.That(_builds, Is.EqualTo(2));
        }

        [Test]
        public void EntityFollowsEnabledState_UnlessTheOwnerReleasesIt([Values] bool releasedOnDisable)
        {
            var system = _world.GetOrCreateSystemManaged<SyncHybridEntityManagedSystem>();
            _owner.Ensure(_behaviour, Build, releasedOnDisable);
            system.Update();
            Assert.That(_world.EntityManager.IsEnabled(_owner.Entity), Is.True);

            _behaviour.enabled = false;
            system.Update();
            Assert.That(_world.EntityManager.IsEnabled(_owner.Entity), Is.EqualTo(releasedOnDisable));

            _behaviour.enabled = true;
            system.Update();
            Assert.That(_world.EntityManager.IsEnabled(_owner.Entity), Is.True);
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

        [Test]
        public void CullingMask_FollowsTheObjectToAnotherScene()
        {
            var system = _world.GetOrCreateSystemManaged<HybridEntitySceneCullingMaskSystem>();
            _owner.Ensure(_behaviour, Build, true);
            system.Update();
            Assert.That(Mask(), Is.EqualTo(EditorSceneManager.GetSceneCullingMask(_gameObject.scene)));

            Scene preview = EditorSceneManager.NewPreviewScene();
            try
            {
                Assert.That(EditorSceneManager.GetSceneCullingMask(preview), Is.Not.EqualTo(Mask()));
                SceneManager.MoveGameObjectToScene(_gameObject, preview);
                system.Update();
                Assert.That(Mask(), Is.EqualTo(EditorSceneManager.GetSceneCullingMask(preview)));

                EditorSceneManager.SetSceneCullingMask(preview, 1ul << 40);
                system.Update();
                Assert.That(Mask(), Is.EqualTo(1ul << 40));
            }
            finally
            {
                Object.DestroyImmediate(_gameObject);
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        private ulong Mask() => InternalEditorRenderData.GetSceneCullingMask(_world.EntityManager, _owner.Entity);

        private void Build(ref EntityCommands.EntityManagerCommands commands)
        {
            _builds++;
            commands.AddComponent(new LocalToWorld { Value = float4x4.identity });
        }
    }
}
