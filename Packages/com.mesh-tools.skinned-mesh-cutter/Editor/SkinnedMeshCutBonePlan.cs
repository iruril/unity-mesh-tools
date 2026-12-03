using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace MeshTools.Dismemberment.Editor
{
    /// <summary>한쪽 절단 결과의 스킨, 상위 경로, 선택한 보조 본을 모은다.</summary>
    public sealed class SkinnedMeshCutBonePlan
    {
        public enum Reason { Ancestor, RetainedBranch, Renderer, RootBone, SkinWeight }
        public enum BranchToggle { None, Exclude, Include }

        private readonly Transform model;
        private readonly HashSet<Transform> excluded = new HashSet<Transform>();
        private readonly HashSet<Transform> rigRoots = new HashSet<Transform>();
        private readonly HashSet<Transform> includedRoots = new HashSet<Transform>();
        private readonly HashSet<Transform> rendererNodes = new HashSet<Transform>();
        private readonly Dictionary<Transform, Reason> entries = new Dictionary<Transform, Reason>();

        public IReadOnlyDictionary<Transform, Reason> Entries => entries;
        public IEnumerable<Transform> ExcludedBranches => excluded;

        /// <summary>선택한 출력 리그의 가지와 제외 설정을 모은다. 스키닝 필수 본의 보존 여부는 Entries가 담당한다.</summary>
        public IReadOnlyDictionary<Transform, bool> GetBranchInclusion()
        {
            var branches = new Dictionary<Transform, bool>();
            foreach (var root in includedRoots) Collect(root, ExcludedAncestor(root) == null);
            foreach (var pair in entries)
                if (pair.Value == Reason.SkinWeight && pair.Key != model && !branches.ContainsKey(pair.Key))
                    branches.Add(pair.Key, ExcludedAncestor(pair.Key) == null);
            return branches;

            void Collect(Transform bone, bool include)
            {
                if (UnusedRigNode(bone) || branches.ContainsKey(bone)) return;
                include = include && !excluded.Contains(bone);
                if (bone != model) branches.Add(bone, include);
                foreach (Transform child in bone) Collect(child, include);
            }
        }

        private Transform ExcludedAncestor(Transform bone)
        {
            Transform highest = null;
            for (var node = bone; node != null && node != model; node = node.parent)
                if (excluded.Contains(node)) highest = node;
            return highest;
        }

        /// <summary>클릭한 본 자체와 모든 자손에 적용할 제외 목록을 반환한다.</summary>
        public Transform[] SetBranchIncluded(Transform bone, bool include)
        {
            if (bone == null || bone == model || !bone.IsChildOf(model))
                throw new ArgumentException("모델 하위의 가지를 선택하세요.");
            ValidatePath(bone);
            var ancestor = ExcludedAncestor(bone);
            if (!include && ancestor != null) return excluded.ToArray();
            var replaced = ancestor != null ? ancestor : bone;
            var next = new HashSet<Transform>(excluded.Where(root => !root.IsChildOf(replaced)));
            if (!include) next.Add(bone);
            else if (ancestor != null)
            {
                // 제외된 조상 아래에서 한 가지만 복원하면 경로상의 형제 가지들은 계속 제외한다.
                for (var child = bone; child != ancestor; child = child.parent)
                    foreach (Transform sibling in child.parent)
                        if (sibling != child)
                        {
                            ValidatePath(sibling);
                            next.Add(sibling);
                        }
            }
            return next.ToArray();
        }

        /// <summary>이미 일부만 제외된 경우에는 남은 자식도 제외하고, 전부 제외된 경우에 다시 포함한다.</summary>
        public BranchToggle GetBranchToggle(Transform bone)
        {
            if (bone == null || !bone.IsChildOf(model)) return BranchToggle.None;
            for (var parent = bone.parent; parent != null; parent = parent.parent)
                if (excluded.Contains(parent)) return BranchToggle.None;
            if (excluded.Contains(bone)) return BranchToggle.Include;
            if (bone.childCount == 0) return BranchToggle.None;
            foreach (Transform child in bone)
                if (!excluded.Contains(child)) return BranchToggle.Exclude;
            return BranchToggle.Include;
        }

        public Transform[] ToggleBranch(Transform bone)
        {
            var edit = GetBranchToggle(bone);
            if (edit == BranchToggle.None) throw new InvalidOperationException("전환할 자식 가지가 없습니다.");
            if (excluded.Contains(bone)) return excluded.Where(root => root != bone).ToArray();
            return EditChildBranches(bone, edit == BranchToggle.Include);
        }

        /// <summary>선택한 본 밑의 보조 가지 정책만 바꾼 새 제외 목록을 만든다.</summary>
        public Transform[] EditChildBranches(Transform parent, bool include)
        {
            if (parent == null || !parent.IsChildOf(model)) throw new ArgumentException("모델의 본을 선택하세요.");
            if (excluded.Any(root => parent.IsChildOf(root)))
                throw new InvalidOperationException("상위의 제외 가지를 먼저 복원하세요.");
            var next = new HashSet<Transform>(excluded.Where(root => !root.IsChildOf(parent)));
            if (!include)
                foreach (Transform child in parent)
                {
                    ValidatePath(child);
                    next.Add(child);
                }
            return next.ToArray();
        }

        public SkinnedMeshCutBonePlan(Transform model, IEnumerable<SkinnedMeshRenderer> modelSkins,
            IEnumerable<string> excludedBranches)
        {
            this.model = model != null ? model : throw new ArgumentNullException(nameof(model));
            foreach (var skin in modelSkins)
            {
                if (skin.rootBone != null) rigRoots.Add(skin.rootBone);
                rendererNodes.Add(skin.transform);
            }
            foreach (string path in excludedBranches ?? Array.Empty<string>())
            {
                var branch = string.IsNullOrEmpty(path) ? null : model.Find(path);
                if (branch == null) throw new InvalidOperationException("제외할 본 가지를 찾지 못했습니다: " + path);
                ValidatePath(branch);
                excluded.Add(branch);
            }
        }

        public void AddRenderer(SkinnedMeshRenderer source, int[] usedBoneIndices)
        {
            Require(source.transform, Reason.Renderer);
            var bones = source.bones;
            foreach (int index in usedBoneIndices) Require(bones[index], Reason.SkinWeight);
            if (source.rootBone != null)
            {
                Require(source.rootBone, Reason.RootBone);
                includedRoots.Add(source.rootBone);
            }
            else
                foreach (int index in usedBoneIndices) includedRoots.Add(bones[index]);
        }

        public void IncludeRetainedBranches()
        {
            foreach (var root in includedRoots)
            {
                bool skip = false;
                for (Transform t = root; t != null; t = t.parent)
                {
                    if (excluded.Contains(t)) { skip = true; break; }
                    if (t == model) break;
                }
                if (!skip) Include(root);
            }
        }

        private void Include(Transform bone)
        {
            if (excluded.Contains(bone) || UnusedRigNode(bone)) return;
            Require(bone, Reason.RetainedBranch);
            foreach (Transform child in bone) Include(child);
        }

        private bool UnusedRigNode(Transform bone) =>
            (rigRoots.Contains(bone) && !includedRoots.Contains(bone))
            || (rendererNodes.Contains(bone) && !entries.ContainsKey(bone));

        private void ValidatePath(Transform bone)
        {
            for (var t = bone; t != model; t = t.parent)
            {
                if (t == null || t.parent == null) throw new InvalidOperationException("모델 외부의 본을 연결할 수 없습니다.");
                if (t.name.Length == 0 || t.name.Contains("/"))
                    throw new InvalidOperationException("본 경로에 사용할 수 없는 이름입니다: " + t.name);
                foreach (Transform sibling in t.parent)
                    if (sibling != t && sibling.name == t.name)
                        throw new InvalidOperationException("같은 부모 아래 본 이름이 중복됩니다: " + t.name);
            }
        }

        private void Require(Transform bone, Reason reason)
        {
            if (bone == null) throw new InvalidOperationException("스킨이 참조하는 본이 없습니다.");
            if (entries.TryGetValue(bone, out var existing))
            {
                if (reason > existing) entries[bone] = reason;
                return;
            }
            if (bone != model)
            {
                ValidatePath(bone);
                Require(bone.parent, Reason.Ancestor);
            }
            entries.Add(bone, reason);
        }

        /// <summary>원본과 대응하는 출력 본 및 스킨 인덱스를 프리팹에 직렬화한다.</summary>
        public SkinnedMeshCutBoneMap WriteTo(GameObject output, Func<Transform, Transform> outputBone,
            IEnumerable<SkinnedMeshRenderer> outputSkins)
        {
            var ordered = entries.Keys.OrderBy(t => AnimationUtility.CalculateTransformPath(t, model), StringComparer.Ordinal).ToArray();
            var bindings = new SkinnedMeshCutBoneMap.Bone[ordered.Length];
            var indices = new Dictionary<Transform, int>();
            for (int i = 0; i < ordered.Length; i++)
            {
                var source = ordered[i];
                var target = outputBone(source);
                bindings[i] = new SkinnedMeshCutBoneMap.Bone
                {
                    Name = source.name, Target = target, Parent = i == 0 ? -1 : indices[target.parent]
                };
                indices.Add(target, i);
            }
            var skins = outputSkins.Select(skin => new SkinnedMeshCutBoneMap.Skin
            {
                Renderer = skin, Root = indices[skin.rootBone], Bones = skin.bones.Select(bone => indices[bone]).ToArray()
            }).ToArray();
            var map = output.AddComponent<SkinnedMeshCutBoneMap>();
            map.Configure(bindings, skins);
            return map;
        }
    }
}
