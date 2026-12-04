using System;
using UnityEngine;

namespace MeshTools.Dismemberment
{
    [RequireComponent(typeof(SkinnedMeshRenderer)), DisallowMultipleComponent]
    public sealed class SkinnedMeshCutSeams : MonoBehaviour
    {
        [Serializable]
        public struct Slot { public int group, source; }

        [Serializable]
        public sealed class Pose
        {
            public string surface;
            public int layout;
            public Matrix4x4[] bindposes;
        }

        [SerializeField] private string m_surface;
        [SerializeField] private Slot[] m_slots = Array.Empty<Slot>();
        private SkinnedMeshRenderer m_skin;
        private Mesh m_shared, m_instance;
        private Transform[] m_original, m_current;
        private Matrix4x4[] m_bind, m_currentBind;
        private bool[] m_cut;
        private int m_active;
        private int m_layout;
        public string Surface => m_surface;

        public void Configure(string surface, Slot[] slots)
        {
            m_surface = surface;
            m_slots = slots ?? Array.Empty<Slot>();
        }

        private void Prepare()
        {
            if (m_instance != null) return;
            m_skin = GetComponent<SkinnedMeshRenderer>();
            m_shared = m_skin.sharedMesh;
            m_bind = m_shared.bindposes;
            m_original = m_skin.bones;
            m_current = (Transform[])m_original.Clone();
            m_currentBind = (Matrix4x4[])m_bind.Clone();
            int groups = 0;
            foreach (var slot in m_slots)
            {
                groups = Math.Max(groups, slot.group + 1);
                m_layout = AppendLayout(m_layout, slot);
            }
            m_cut = new bool[groups];
            m_instance = Instantiate(m_shared);
            m_instance.hideFlags = HideFlags.DontSave;
        }

        /// <summary>동일 그룹을 다시 호출해도 절단 순간의 자세는 유지한다.</summary>
        public void SetCut(int group, Transform anchor, bool cut)
        {
            if (group < 0 || m_slots.Length == 0 || (!cut && m_instance == null)) return;
            Prepare();
            if (group >= m_cut.Length || m_cut[group] == cut) return;
            if (cut && anchor == null) throw new ArgumentNullException(nameof(anchor));
            var toAnchor = cut ? anchor.worldToLocalMatrix : Matrix4x4.identity;
            int first = m_bind.Length - m_slots.Length;
            for (int i = 0; i < m_slots.Length; i++)
            {
                var slot = m_slots[i];
                if (slot.group != group) continue;
                int index = first + i;
                m_current[index] = cut ? anchor : m_original[index];
                m_currentBind[index] = cut ? toAnchor * m_original[index].localToWorldMatrix * m_bind[index] : m_bind[index];
            }
            m_cut[group] = cut;
            m_active += cut ? 1 : -1;
            Apply();
        }

        private void Apply()
        {
            if (m_active != 0) m_instance.bindposes = m_currentBind;
            var mesh = m_active == 0 ? m_shared : m_instance;
            if (m_skin.sharedMesh != mesh) m_skin.sharedMesh = mesh;
            m_skin.bones = m_current;
        }

        public Pose Capture(Pose reuse = null)
        {
            if (m_active == 0) return null;
            var pose = reuse ?? new Pose();
            pose.surface = m_surface;
            pose.layout = m_layout;
            if (pose.bindposes == null || pose.bindposes.Length != m_slots.Length)
                pose.bindposes = new Matrix4x4[m_slots.Length];
            Array.Copy(m_currentBind, m_bind.Length - m_slots.Length, pose.bindposes, 0, m_slots.Length);
            return pose;
        }

        public void Restore(Pose pose)
        {
            if (m_active == 0) return;
            var saved = MatchingBindposes(pose);
            int first = m_bind.Length - m_slots.Length;
            for (int i = 0; i < m_slots.Length; i++)
            {
                int index = first + i;
                if (!m_cut[m_slots[i].group]) continue;
                m_currentBind[index] = saved != null && i < saved.Length ? saved[i]
                    : m_current[index].worldToLocalMatrix * m_original[index].localToWorldMatrix * m_bind[index];
            }
            Apply();
        }

        private static int AppendLayout(int layout, Slot slot)
            => unchecked((layout * 31 + slot.group + 1) * 31 + slot.source + 1);

        private Matrix4x4[] MatchingBindposes(Pose pose)
        {
            if (pose?.bindposes == null || pose.surface != m_surface || pose.bindposes.Length > m_slots.Length)
                return null;
            int length = pose.bindposes.Length;
            int layout = m_layout;
            if (length < m_slots.Length)
            {
                // 이전 저장 뒤에 외피 본 슬롯만 추가됐다면 당시의 단면 자세를 그대로 복원한다.
                layout = 0;
                for (int i = 0; i < length; i++) layout = AppendLayout(layout, m_slots[i]);
            }
            return pose.layout == layout ? pose.bindposes : null;
        }

        public void ResetCuts()
        {
            if (m_active == 0) return;
            Array.Clear(m_cut, 0, m_cut.Length);
            Array.Copy(m_original, m_current, m_original.Length);
            Array.Copy(m_bind, m_currentBind, m_bind.Length);
            m_active = 0;
            Apply();
        }

        private void OnDestroy()
        {
            if (m_instance == null) return;
            if (m_skin != null && m_skin.sharedMesh == m_instance)
            {
                m_skin.sharedMesh = m_shared;
                m_skin.bones = m_original;
            }
            if (Application.isPlaying) Destroy(m_instance);
            else DestroyImmediate(m_instance);
        }
    }
}
