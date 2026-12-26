using UnityEngine;

namespace MeshTools.Dismemberment
{
    /// <summary>구부린 채 활성화되는 관절의 축과 허용 각도를 기준 자세에서 다시 계산합니다.</summary>
    internal sealed class RagdollJointRange
    {
        private readonly CharacterJoint joint;
        private readonly Transform parent;
        private readonly Transform bone;
        private readonly Transform tip;
        private readonly Vector3 axis;
        private readonly Quaternion rest;
        private readonly SoftJointLimit low;
        private readonly SoftJointLimit high;

        /// <summary>복제 골격의 원본 축과 한계를 한 번만 읽어 반복 사용 시 보정이 누적되지 않게 합니다.</summary>
        internal RagdollJointRange(CharacterJoint joint, Transform parent, Transform bone, Transform tip)
        {
            this.joint = joint;
            this.parent = parent;
            this.bone = bone;
            this.tip = tip;
            axis = joint.axis.normalized;
            rest = Quaternion.Inverse(joint.connectedBody.transform.rotation) * joint.transform.rotation;
            low = joint.lowTwistLimit;
            high = joint.highTwistLimit;
        }

        /// <summary>표시 본의 굽힘을 빼고 관절이 현재 자세에서 더 움직일 수 있는 각도를 도 단위로 설정합니다.</summary>
        internal void Rebase()
        {
            float shift = tip ? HingeBend() : Twist();
            SoftJointLimit lower = low;
            SoftJointLimit upper = high;
            // 물리 활성화 순간을 포함하는 최소 여유를 두어 범위 밖의 애니메이션에서 폭발적인 반동을 막는다.
            lower.limit = Mathf.Clamp(low.limit + shift, -175f, 0f);
            upper.limit = Mathf.Clamp(high.limit + shift, 0f, 175f);
            joint.lowTwistLimit = lower;
            joint.highTwistLimit = upper;
        }

        /// <summary>한 방향으로 접히는 관절의 실제 굽힘 평면을 따라 굴곡과 신전의 여유를 나눕니다.</summary>
        private float HingeBend()
        {
            Vector3 upper = bone.position - parent.position;
            Vector3 lower = tip.position - bone.position;
            float bend = Vector3.Angle(upper, lower);
            float sign = -low.limit > high.limit ? 1f : -1f;
            Vector3 normal = Vector3.Cross(upper, lower);
            // 곧게 편 구간에서 작은 흔들림으로 회전축이 뒤집히지 않도록 원래 축을 쓴다.
            Vector3 hinge = axis;
            if (bend > 6f && normal.sqrMagnitude > 1e-9f)
            {
                hinge = bone.InverseTransformDirection(normal.normalized) * sign;
            }

            joint.axis = hinge;
            Vector3 side = Vector3.Cross(hinge, bone.InverseTransformDirection(lower));
            if (side.sqrMagnitude > 1e-9f)
            {
                joint.swingAxis = side.normalized;
            }

            return bend * sign;
        }

        /// <summary>구면 관절에서 주축 회전만 추출해 굴곡을 옆 기울기와 분리합니다.</summary>
        private float Twist()
        {
            Quaternion relative = Quaternion.Inverse(parent.rotation) * bone.rotation;
            Quaternion delta = Quaternion.Inverse(rest) * relative;
            float axial = Vector3.Dot(new Vector3(delta.x, delta.y, delta.z), axis);
            return Mathf.DeltaAngle(0f, 2f * Mathf.Rad2Deg * Mathf.Atan2(axial, delta.w));
        }
    }
}
