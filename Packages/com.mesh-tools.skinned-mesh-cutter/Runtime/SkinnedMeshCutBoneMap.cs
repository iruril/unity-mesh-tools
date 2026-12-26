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
        private bool m_independent;

        /// <summary>같은 출력 형식에 반복해서 사용할 원본 본 목록입니다. 원본 캐릭터와 함께 보관합니다.</summary>
        public sealed class PoseSource
        {
            internal readonly Bone[] Layout;
            internal readonly Transform[] Bones;

            /// <summary>검증된 본 순서와 원본의 대응 관계를 보관합니다.</summary>
            internal PoseSource(Bone[] layout, Transform[] bones)
            {
                Layout = layout;
                Bones = bones;
            }
        }

#if UNITY_EDITOR
        /// <summary>제작 시점의 본과 스킨, 모델 피벗을 기록합니다.</summary>
        public void Configure(Bone[] bones, Skin[] skins)
        {
            m_independent = false;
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

        /// <summary>출력 프리팹의 경로로 원본을 한 번 검색합니다. 원본의 본 이름이나 계층이 바뀌면 다시 호출합니다.</summary>
        public PoseSource ResolvePoseSource(Transform sourceModelRoot)
        {
            CheckRoot(sourceModelRoot);
            ValidateOutput();
            return new PoseSource(m_bones, Resolve(sourceModelRoot));
        }

        /// <summary>원본을 다시 검색하지 않고 같은 형식의 독립 출력에 자세를 적용합니다.</summary>
        public void CopyPreparedPose(PoseSource source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            CheckRoot(source.Bones[0]);
            if (source.Layout.Length != m_bones.Length)
                throw new ArgumentException("출력의 본 개수가 다릅니다.", nameof(source));

            // 풀에서 다른 인스턴스가 와도 원본이 같으면 사용할 수 있다. 잘못된 조각에는 일부 자세도 쓰지 않는다.
            for (int i = 0; i < m_bones.Length; i++)
            {
                Bone bone = m_bones[i];
                if (bone.Parent != source.Layout[i].Parent || bone.Name != source.Layout[i].Name)
                    throw new ArgumentException("준비한 원본과 출력의 본 경로가 다릅니다.", nameof(source));
                if (!source.Bones[i] || (i > 0 && source.Bones[i].parent != source.Bones[bone.Parent]))
                    throw new InvalidOperationException("준비한 원본 본 계층이 변경되었습니다: " + bone.Name);
            }

            ValidateOutput();
            CopyTransforms(source.Bones);
            if (!m_independent) ConnectSkins(null);
        }

        /// <summary>기존 단발 호출은 매번 경로와 스킨을 검증해 다시 연결합니다.</summary>
        private void Apply(Transform sourceModelRoot, bool bind)
        {
            CheckRoot(sourceModelRoot);
            ValidateOutput();
            var sources = Resolve(sourceModelRoot);
            CopyTransforms(sources);
            ConnectSkins(bind ? sources : null);
        }

        /// <summary>원본과 출력의 독립성 및 저장된 연결 정보를 확인합니다.</summary>
        private void CheckRoot(Transform sourceModelRoot)
        {
            if (sourceModelRoot == null) throw new ArgumentNullException(nameof(sourceModelRoot));
            if (sourceModelRoot.IsChildOf(transform))
                throw new ArgumentException("원본 골격은 절단 출력 외부에 있어야 합니다.", nameof(sourceModelRoot));
            if (m_bones == null || m_bones.Length == 0 || m_skins == null)
                throw new InvalidOperationException("절단 출력에 저장된 본 연결이 없습니다.");
        }

        /// <summary>출력의 본 계층과 렌더러를 자세 적용 전에 검사합니다.</summary>
        private void ValidateOutput()
        {
            for (int i = 0; i < m_bones.Length; i++)
            {
                Bone bone = m_bones[i];
                var parent = i == 0 ? transform : m_bones[bone.Parent].Target;
                if (bone.Target == null || bone.Target.parent != parent)
                    throw new InvalidOperationException("출력 본 계층이 변경되었습니다: " + bone.Name);
            }
            foreach (var skin in m_skins)
                if (skin.Renderer == null) throw new InvalidOperationException("출력 스킨을 찾지 못했습니다.");
        }

        /// <summary>같은 이름의 형제가 없는지 확인하고 원본의 본을 출력 순서대로 찾습니다.</summary>
        private Transform[] Resolve(Transform root)
        {
            var sources = new Transform[m_bones.Length];
            sources[0] = root;
            for (int i = 1; i < m_bones.Length; i++)
            {
                Bone bone = m_bones[i];
                sources[i] = FindChild(sources[bone.Parent], bone.Name);
            }
            return sources;
        }

        /// <summary>제작 시 오프셋을 보존하면서 피벗과 각 본의 로컬 자세를 복사합니다.</summary>
        private void CopyTransforms(Transform[] sources)
        {
            Matrix4x4 pivot = sources[0].localToWorldMatrix * m_modelToPivot;
            if (transform.parent != null) pivot = transform.parent.worldToLocalMatrix * pivot;
            Vector3 x = pivot.GetColumn(0), y = pivot.GetColumn(1), z = pivot.GetColumn(2);
            Vector3 scale = new Vector3(x.magnitude, y.magnitude, z.magnitude);
            if (scale.x < 1e-7f || scale.y < 1e-7f || scale.z < 1e-7f
                || Mathf.Abs(Vector3.Dot(x.normalized, y.normalized)) > .0001f
                || Mathf.Abs(Vector3.Dot(y.normalized, z.normalized)) > .0001f
                || Mathf.Abs(Vector3.Dot(z.normalized, x.normalized)) > .0001f)
                throw new InvalidOperationException("출력 피벗의 0 스케일 또는 전단 변환은 표현할 수 없습니다.");
            if (Vector3.Dot(Vector3.Cross(x, y), z) < 0) scale.x = -scale.x;
            transform.SetLocalPositionAndRotation(pivot.GetColumn(3), Quaternion.LookRotation(z, y));
            transform.localScale = scale;
            for (int i = 1; i < m_bones.Length; i++)
            {
                Transform target = m_bones[i].Target;
                sources[i].GetLocalPositionAndRotation(out Vector3 position, out Quaternion rotation);
                target.SetLocalPositionAndRotation(position, rotation);
                target.localScale = sources[i].localScale;
            }
        }

        /// <summary>원본을 지정하지 않은 경우 각 스킨을 독립 골격에 연결합니다.</summary>
        private void ConnectSkins(Transform[] sources)
        {
            m_independent = false;
            foreach (var skin in m_skins)
            {
                var bones = new Transform[skin.Bones.Length];
                for (int i = 0; i < bones.Length; i++)
                {
                    int index = skin.Bones[i];
                    bones[i] = sources == null ? m_bones[index].Target : sources[index];
                }
                skin.Renderer.bones = bones;
                skin.Renderer.rootBone = sources == null ? m_bones[skin.Root].Target : sources[skin.Root];
            }
            m_independent = sources == null;
        }

        /// <summary>부모 바로 아래에서 이름이 일치하는 본을 중복 없이 찾습니다.</summary>
        private static Transform FindChild(Transform parent, string name)
        {
            Transform match = null;
            int count = parent.childCount;
            for (int i = 0; i < count; i++)
            {
                Transform child = parent.GetChild(i);
                if (child.name != name) continue;
                if (match != null) throw new InvalidOperationException("원본 본 이름이 중복됩니다: " + name);
                match = child;
            }
            if (match == null) throw new InvalidOperationException("원본 본을 찾지 못했습니다: " + parent.name + "/" + name);
            return match;
        }
    }
}
