using System;
using System.Collections.Generic;
using FireAlt.Core.EntityCommands;
using Unity.Entities;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace FireAlt.Core
{
    public delegate void HybridEntityBuild(ref EntityManagerCommands commands);

    /// <summary>An entity a MonoBehaviour owns in the default world, rebuilt whenever that world is recreated.</summary>
    public struct HybridEntityOwner
    {
        private int _id;

        public readonly bool IsRegistered => _id != 0 && HybridEntityOwnerRegistry.Records.ContainsKey(_id);

        public readonly Entity Entity => TryGetRecord(out var record) && record.IsLive ? record.Entity : Entity.Null;

        public readonly World World => TryGetRecord(out var record) && record.IsLive ? record.World : null;

        /// <summary>Registers the owner and creates its entity once the default world exists.</summary>
        /// <param name="releasedOnDisable">
        /// The owner calls <see cref="Release"/> in OnDisable, so its entity never outlives the enabled state. Such owners cost
        /// nothing per frame. The others are asked every frame whether they are enabled.
        /// </param>
        public void Ensure(MonoBehaviour owner, HybridEntityBuild build, bool releasedOnDisable = false)
        {
            if (owner == null)
            {
                throw new ArgumentNullException(nameof(owner));
            }

            if (!TryGetRecord(out var record))
            {
                record = new HybridEntityOwnerRegistry.Record();
                _id = HybridEntityOwnerRegistry.Add(record);
            }

            record.Owner = owner;
            record.ReleasedOnDisable = releasedOnDisable;
            record.Build = build ?? throw new ArgumentNullException(nameof(build));
#if UNITY_EDITOR
            // Entities creates its Edit Mode world only for SubScenes and its own windows,
            // and Edit Mode runs the player loop only when asked.
            if (!Application.isPlaying)
            {
#if !UNITY_7000_0_OR_NEWER
                DefaultWorldInitialization.DefaultLazyEditModeInitialize();
#endif
                UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
            }
#endif
            record.Ensure();
        }

        /// <summary>Destroys the entity and builds it again.</summary>
        public readonly void Rebuild()
        {
            if (TryGetRecord(out var record))
            {
                record.Destroy();
                record.Ensure();
            }
        }

        /// <summary>Destroys the entity and unregisters the owner.</summary>
        public void Release()
        {
            if (TryGetRecord(out var record))
            {
                record.Destroy();
                HybridEntityOwnerRegistry.Remove(_id);
            }

            _id = 0;
        }

        private readonly bool TryGetRecord(out HybridEntityOwnerRegistry.Record record)
        {
            record = null;
            return _id != 0 && HybridEntityOwnerRegistry.Records.TryGetValue(_id, out record);
        }
    }

    [NoAutoStaticsCleanup]
    internal static class HybridEntityOwnerRegistry
    {
        public static readonly Dictionary<int, Record> Records = new();

        private static readonly List<int> Stale = new();
        private static int _nextId;

        /// <summary>Changes with every record that is added, removed, or gains or loses its entity.</summary>
        public static int Version { get; private set; }

        public static int Add(Record record)
        {
            int id = ++_nextId;
            Records.Add(id, record);
            Version++;
            return id;
        }

        public static void Remove(int id)
        {
            Records.Remove(id);
            Version++;
        }

        public static void EnsureAll(World world)
        {
            if (Records.Count == 0 || world != World.DefaultGameObjectInjectionWorld)
            {
                return;
            }

            Stale.Clear();
            foreach (var pair in Records)
            {
                if (pair.Value.Owner == null)
                {
                    Stale.Add(pair.Key);
                    continue;
                }

                if (pair.Value.FailedWorld == world)
                {
                    continue;
                }

                try
                {
                    pair.Value.Ensure();
                }
                catch (Exception exception)
                {
                    pair.Value.FailedWorld = world;
                    Debug.LogException(exception, pair.Value.Owner);
                }
            }

            foreach (int id in Stale)
            {
                Records[id].Destroy();
                Remove(id);
            }
        }

        internal sealed class Record
        {
            public MonoBehaviour Owner;
            public HybridEntityBuild Build;
            public World World;
            public Entity Entity;
            public World FailedWorld;
            public bool ReleasedOnDisable;

            public bool IsLive => World is { IsCreated: true } && World.EntityManager.Exists(Entity);

            public void Ensure()
            {
                var world = World.DefaultGameObjectInjectionWorld;
                if (world is not { IsCreated: true } || (World == world && IsLive))
                {
                    return;
                }

                Destroy();
                FailedWorld = null;
                var entityManager = world.EntityManager;
                var commands = new EntityManagerCommands(entityManager);
                var entity = commands.CreateEntity();
                entityManager.AddComponentData(entity, new HybridEntitySync(Owner, true));
                if (ReleasedOnDisable)
                {
                    entityManager.AddComponent<HybridEntityReleasedOnDisable>(entity);
                }

#if UNITY_EDITOR
                entityManager.SetName(entity, Owner.name);
#endif
                try
                {
                    Build(ref commands);
                }
                catch
                {
                    entityManager.DestroyEntity(entity);
                    throw;
                }

                World = world;
                Entity = entity;
            }

            public void Destroy()
            {
                if (IsLive)
                {
                    World.EntityManager.DestroyEntity(Entity);
                }

                World = null;
                Entity = Entity.Null;
                Version++;
            }
        }
    }
}
