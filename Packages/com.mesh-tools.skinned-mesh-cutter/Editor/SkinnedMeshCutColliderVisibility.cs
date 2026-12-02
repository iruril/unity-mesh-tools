using System;
using System.Collections.Generic;
using UnityEngine;

namespace MeshTools.Dismemberment.Editor
{
    /// <summary>콜라이더가 연결된 본을 기준으로 체크한 메쉬와 공유하는 형상을 찾는다.</summary>
    public sealed class SkinnedMeshCutColliderVisibility
    {
        private readonly Dictionary<Transform, bool> owners = new Dictionary<Transform, bool>();
        private readonly bool hasSelection;

        public SkinnedMeshCutColliderVisibility(SkinnedMeshRenderer[] sources, SkinnedMeshRenderer[] selected,
            Func<Transform, Transform> map = null)
        {
            var included = new HashSet<SkinnedMeshRenderer>(selected);
            hasSelection = included.Count != 0;
            var original = new Dictionary<Transform, bool>();
            foreach (var skin in sources)
            {
                bool visible = included.Contains(skin);
                Register(skin.transform, visible);
                Transform root = SkinnedMeshCutterWindowBase.RigRoot(skin);
                foreach (var bone in skin.bones) RegisterPath(bone, root, visible);
                RegisterPath(skin.rootBone, root, visible);
            }
            foreach (var pair in original)
            {
                Transform node = map == null ? pair.Key : map(pair.Key);
                if (node != null) owners[node] = pair.Value;
            }

            void RegisterPath(Transform node, Transform root, bool visible)
            {
                for (; node != null; node = node.parent)
                {
                    Register(node, visible);
                    if (node == root) break;
                }
            }

            void Register(Transform node, bool visible)
            {
                if (visible || !original.ContainsKey(node)) original[node] = visible;
            }
        }

        public bool IsSelectedBone(Transform bone)
            => bone != null && owners.TryGetValue(bone, out bool selected) && selected;

        public bool Includes(Transform shape)
        {
            for (Transform node = shape; node != null; node = node.parent)
                if (owners.TryGetValue(node, out bool selected)) return selected;
            // 스킨이 소유하지 않는 수동 부속물은 호출자가 구성한 후보를 유지한다.
            return hasSelection;
        }
    }
}
