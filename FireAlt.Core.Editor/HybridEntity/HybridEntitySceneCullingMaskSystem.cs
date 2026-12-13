using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using FireAlt.Core.Groups;
using Unity.Entities;
using UnityEditor.SceneManagement;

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

        [SuppressMessage("FireAlt.Analyzers", "FA1001", Justification = "The mask changes only when an object moves "
            + "between scenes, which is rare.")]
        protected override void OnUpdate()
        {
            _masks.Clear();
            foreach (var (link, entity) in SystemAPI.Query<RefRO<HybridEntitySync>>()
                         .WithEntityAccess()
                         .WithOptions(EntityQueryOptions.IncludeDisabledEntities))
            {
                var monoBehaviour = link.ValueRO.MonoBehaviour.Value;
                if (monoBehaviour == null)
                {
                    continue;
                }

                _masks.Add((entity, EditorSceneManager.GetSceneCullingMask(monoBehaviour.gameObject.scene)));
            }

            foreach (var (entity, mask) in _masks)
            {
                InternalEditorRenderData.SetSceneCullingMask(EntityManager, entity, mask);
            }
        }
    }
}
