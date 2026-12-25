using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using FireAlt.Core.Groups;
using Unity.Entities;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace FireAlt.Core.Editor
{
    /// <summary>Gives hybrid entities their GameObject scene's culling mask, so Prefab Mode instances draw only in their stage.</summary>
    [RequireMatchingQueriesForUpdate]
    [WorldSystemFilter(WorldSystemFilterFlags.Editor | WorldSystemFilterFlags.Default)]
    [UpdateInGroup(typeof(BeforeTransformSystemGroup))]
    [UpdateAfter(typeof(SyncHybridEntityManagedSystem))]
    public partial class HybridEntitySceneCullingMaskSystem : SystemBase
    {
        private readonly List<(Entity Entity, ulong Mask)> _masks = new();
        private readonly Dictionary<Scene, (ulong Mask, int Roots)> _scenes = new();
        private bool _hierarchyChanged = true;
        private int _entityVersion;

        protected override void OnCreate()
        {
            EditorApplication.hierarchyChanged += OnHierarchyChanged;
        }

        protected override void OnDestroy()
        {
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
        }

        [SuppressMessage("FireAlt.Analyzers", "FA1001", Justification = "The mask changes only when an object moves "
            + "between scenes, which is rare.")]
        protected override void OnUpdate()
        {
            // Masks follow from new entities, objects that move between scenes, and scenes that get another mask.
            if (!_hierarchyChanged && _entityVersion == EntityManager.GetComponentOrderVersion<HybridEntitySync>()
                && !ScenesChanged())
            {
                return;
            }

            _hierarchyChanged = false;
            _masks.Clear();
            _scenes.Clear();
            Scene lastScene = default;
            ulong mask = 0;
            foreach (var (link, entity) in SystemAPI.Query<RefRO<HybridEntitySync>>()
                         .WithEntityAccess()
                         .WithOptions(EntityQueryOptions.IncludeDisabledEntities))
            {
                var monoBehaviour = link.ValueRO.MonoBehaviour.Value;
                if (monoBehaviour == null)
                {
                    continue;
                }

                Scene scene = monoBehaviour.gameObject.scene;
                if (scene != lastScene)
                {
                    mask = EditorSceneManager.GetSceneCullingMask(scene);
                    _scenes[scene] = (mask, scene.rootCount);
                    lastScene = scene;
                }

                _masks.Add((entity, mask));
            }

            foreach (var (entity, sceneMask) in _masks)
            {
                InternalEditorRenderData.SetSceneCullingMask(EntityManager, entity, sceneMask);
            }

            _entityVersion = EntityManager.GetComponentOrderVersion<HybridEntitySync>();
        }

        private void OnHierarchyChanged() => _hierarchyChanged = true;

        // The hierarchy event leaves out preview scenes, but every object that moves there leaves a scene.
        private bool ScenesChanged()
        {
            foreach (var (scene, known) in _scenes)
            {
                if (!scene.IsValid() || scene.rootCount != known.Roots || EditorSceneManager.GetSceneCullingMask(scene) != known.Mask)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
