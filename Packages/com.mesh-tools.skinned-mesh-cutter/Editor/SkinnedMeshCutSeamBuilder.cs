using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace MeshTools.Dismemberment.Editor
{
    public static class SkinnedMeshCutSeamBuilder
    {
        /// <summary>내보낼 메시의 단면과 같은 위치의 외피가 전용 본 슬롯을 사용하도록 한다.
        /// 재질 슬롯을 합치기 전에 호출한다. 음수 그룹은 원래 표면이다.</summary>
        public static SkinnedMeshCutSeams.Slot[] Prepare(Mesh mesh, IReadOnlyList<int> submeshGroups)
        {
            if (mesh == null || !mesh.isReadable || submeshGroups == null || submeshGroups.Count != mesh.subMeshCount)
                throw new ArgumentException("메시와 서브메시별 단면 그룹이 필요합니다.");
            var vertices = mesh.vertices;
            // 절단기가 같은 교차점에서 복제한 단면·외피·UV 경계만 묶는다. 가까이 겹친 다른 표면은 보존한다.
            var owners = new Dictionary<Vector3, int>();
            for (int i = 0; i < mesh.subMeshCount; i++)
            {
                int group = submeshGroups[i];
                if (group < 0) continue;
                foreach (int index in mesh.GetTriangles(i))
                {
                    var position = vertices[index];
                    if (owners.TryGetValue(position, out int previous) && previous != group)
                        owners[position] = -1;
                    else owners[position] = group;
                }
            }
            if (owners.Count == 0) return Array.Empty<SkinnedMeshCutSeams.Slot>();
            var poses = new List<Matrix4x4>(mesh.bindposes);
            int originalCount = poses.Count;
            var slots = new List<SkinnedMeshCutSeams.Slot>();
            var assigned = new Dictionary<(int group, int source), int>();
            var counts = mesh.GetBonesPerVertex();
            var original = mesh.GetAllBoneWeights();
            using var ownedCounts = new NativeArray<byte>(counts, Allocator.Temp);
            var weights = new NativeArray<BoneWeight1>(original, Allocator.Temp);
            try
            {
                int offset = 0;
                for (int i = 0; i < vertices.Length; i++)
                {
                    int start = offset;
                    offset += ownedCounts[i];
                    if (!owners.TryGetValue(vertices[i], out int group) || group < 0) continue;
                    for (int j = start; j < offset; j++)
                    {
                        var weight = weights[j];
                        var key = (group, weight.boneIndex);
                        if (!assigned.TryGetValue(key, out int duplicate))
                        {
                            duplicate = originalCount + slots.Count;
                            assigned.Add(key, duplicate);
                            slots.Add(new SkinnedMeshCutSeams.Slot { group = group, source = weight.boneIndex });
                            poses.Add(poses[weight.boneIndex]);
                        }
                        weight.boneIndex = duplicate;
                        weights[j] = weight;
                    }
                }
                mesh.bindposes = poses.ToArray();
                mesh.SetBoneWeights(ownedCounts, weights);
            }
            finally { weights.Dispose(); }
            return slots.ToArray();
        }

        /// <summary>몸통 외피의 가중치 중 절단 가지에 속하는 본만 그 부위의 슬롯으로 연결한다.
        /// 기존 단면 슬롯을 유지하므로 아직 붙어 있는 부위의 접합선은 원래 스키닝을 따른다.</summary>
        public static SkinnedMeshCutSeams.Slot[] IncludeDetachedBranches(Mesh mesh, SkinnedMeshCutSeams.Slot[] slots,
            IReadOnlyList<Transform> originalBones, IReadOnlyList<Transform[]> rootsByGroup)
        {
            if (mesh == null || !mesh.isReadable || slots == null || originalBones == null || rootsByGroup == null
                || mesh.bindposeCount != originalBones.Count + slots.Length)
                throw new ArgumentException("출력 메시의 원본 본과 단면 슬롯을 확인하세요.");

            var roots = new Dictionary<Transform, int>();
            for (int group = 0; group < rootsByGroup.Count; group++)
                foreach (var root in rootsByGroup[group] ?? Array.Empty<Transform>())
                {
                    if (root == null) continue;
                    if (roots.TryGetValue(root, out int existing) && existing != group)
                        throw new ArgumentException("같은 절단 가지의 루트를 여러 그룹에 지정했습니다: " + root.name);
                    roots[root] = group;
                }
            if (roots.Count == 0) return slots;

            int count = originalBones.Count;
            var groups = new int[count];
            for (int i = 0; i < count; i++)
            {
                groups[i] = -1;
                for (var bone = originalBones[i]; bone != null; bone = bone.parent)
                    if (roots.TryGetValue(bone, out int group)) { groups[i] = group; break; }
            }
            var remap = new int[count];
            Array.Fill(remap, -1);
            for (int i = 0; i < slots.Length; i++)
                if (groups[slots[i].source] == slots[i].group) remap[slots[i].source] = count + i;

            var expanded = new List<SkinnedMeshCutSeams.Slot>(slots);
            using var buffer = new NativeArray<BoneWeight1>(mesh.GetAllBoneWeights(), Allocator.Temp);
            var weights = buffer;
            bool changed = false;
            for (int i = 0; i < weights.Length; i++)
            {
                var weight = weights[i];
                int source = weight.boneIndex;
                if (source >= count || groups[source] < 0 || weight.weight <= 0f) continue;
                if (remap[source] < 0)
                {
                    remap[source] = count + expanded.Count;
                    expanded.Add(new SkinnedMeshCutSeams.Slot { group = groups[source], source = source });
                }
                weight.boneIndex = remap[source];
                weights[i] = weight;
                changed = true;
            }
            if (!changed) return slots;
            using var counts = new NativeArray<byte>(mesh.GetBonesPerVertex(), Allocator.Temp);
            if (expanded.Count > slots.Length)
            {
                var poses = new List<Matrix4x4>(mesh.bindposes);
                for (int i = slots.Length; i < expanded.Count; i++) poses.Add(poses[expanded[i].source]);
                mesh.bindposes = poses.ToArray();
            }
            mesh.SetBoneWeights(counts, weights);
            return expanded.Count == slots.Length ? slots : expanded.ToArray();
        }
    }
}
