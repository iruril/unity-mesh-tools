using System;
using UnityEngine;

namespace MeshTools.Dismemberment
{
    /// <summary>절단 출력이 원본 골격을 공유하거나 현재 자세에서 독립하도록 연결한다.</summary>
    [DisallowMultipleComponent]
    public sealed class SkinnedMeshCutBoneMap : MonoBehaviour
    {
        [Serializable]
        public struct Bone
        {
            public Transform Target;
            public int Parent;
            public string Name;
        }

        [Serializable]
        public struct Skin
        {
            public SkinnedMeshRenderer Renderer;
            public int Root;
            public int[] Bones;
        }

        [SerializeField] private Bone[] m_bones;
        [SerializeField] private Skin[] m_skins;
        [SerializeField] private Matrix4x4 m_modelToPivot;

#if UNITY_EDITOR
        public void Configure(Bone[] bones, Skin[] skins)
        {
            m_bones = bones;
            m_skins = skins;
            Transform model = bones[0].Target;
            m_modelToPivot = Matrix4x4.TRS(model.localPosition, model.localRotation, model.localScale).inverse;
        }
#endif

        /// <summary>이 출력의 각 스킨이 원본의 본을 직접 사용하도록 연결한다.</summary>
        public void BindToSource(Transform sourceModelRoot) => Apply(sourceModelRoot, true);

        /// <summary>현재 자세를 한 번 복사하고 스킨을 출력의 독립 골격에 연결한다.</summary>
        public void CopyPoseFrom(Transform sourceModelRoot) => Apply(sourceModelRoot, false);

        private void Apply(Transform sourceModelRoot, bool bind)
        {
            if (sourceModelRoot == null) throw new ArgumentNullException(nameof(sourceModelRoot));
            if (sourceModelRoot.IsChildOf(transform))
                throw new ArgumentException("원본 골격은 절단 출력 외부에 있어야 합니다.", nameof(sourceModelRoot));
            if (m_bones == null || m_bones.Length == 0 || m_skins == null)
                throw new InvalidOperationException("절단 출력에 저장된 본 연결이 없습니다.");

            // 모든 경로를 먼저 확인하여 다른 모델에 연결할 때 일부 본만 바뀌는 일을 막는다.
            var sources = new Transform[m_bones.Length];
            var targets = new Transform[m_bones.Length];
            for (int i = 0; i < m_bones.Length; i++)
            {
                Bone bone = m_bones[i];
                var parent = i == 0 ? transform : targets[bone.Parent];
                if (bone.Target == null || bone.Target.parent != parent)
                    throw new InvalidOperationException("출력 본 계층이 변경되었습니다: " + bone.Name);
                targets[i] = bone.Target;
                sources[i] = i == 0 ? sourceModelRoot : FindChild(sources[bone.Parent], bone.Name);
            }
            foreach (var skin in m_skins)
                if (skin.Renderer == null) throw new InvalidOperationException("출력 스킨을 찾지 못했습니다.");

            // 출력 피벗과 모델 루트 사이의 제작 시 오프셋을 보존한다.
            Matrix4x4 pivot = sourceModelRoot.localToWorldMatrix * m_modelToPivot;
            if (transform.parent != null) pivot = transform.parent.worldToLocalMatrix * pivot;
            Vector3 x = pivot.GetColumn(0), y = pivot.GetColumn(1), z = pivot.GetColumn(2);
            Vector3 scale = new Vector3(x.magnitude, y.magnitude, z.magnitude);
            if (scale.x < 1e-7f || scale.y < 1e-7f || scale.z < 1e-7f
                || Mathf.Abs(Vector3.Dot(x.normalized, y.normalized)) > .0001f
                || Mathf.Abs(Vector3.Dot(y.normalized, z.normalized)) > .0001f
                || Mathf.Abs(Vector3.Dot(z.normalized, x.normalized)) > .0001f)
                throw new InvalidOperationException("출력 피벗의 0 스케일 또는 전단 변환은 표현할 수 없습니다.");
            if (Vector3.Dot(Vector3.Cross(x, y), z) < 0) scale.x = -scale.x;
            transform.localPosition = pivot.GetColumn(3);
            transform.localRotation = Quaternion.LookRotation(z, y);
            transform.localScale = scale;
            for (int i = 1; i < targets.Length; i++)
            {
                targets[i].SetLocalPositionAndRotation(sources[i].localPosition, sources[i].localRotation);
                targets[i].localScale = sources[i].localScale;
            }
            var rig = bind ? sources : targets;
            foreach (var skin in m_skins)
            {
                var bones = new Transform[skin.Bones.Length];
                for (int i = 0; i < bones.Length; i++) bones[i] = rig[skin.Bones[i]];
                skin.Renderer.bones = bones;
                skin.Renderer.rootBone = rig[skin.Root];
            }
        }

        private static Transform FindChild(Transform parent, string name)
        {
            Transform match = null;
            foreach (Transform child in parent)
            {
                if (child.name != name) continue;
                if (match != null) throw new InvalidOperationException("원본 본 이름이 중복됩니다: " + name);
                match = child;
            }
            if (match == null) throw new InvalidOperationException("원본 본을 찾지 못했습니다: " + parent.name + "/" + name);
            return match;
        }
    }
}
