using UnityEngine;

namespace MeshTools.Dismemberment
{
    /// <summary>표시 본 하나의 애니메이션 표본과 다음 물리 틱에 전달할 충격을 보관합니다.</summary>
    internal sealed class RagdollPose
    {
        internal readonly Transform Target;
        internal readonly Rigidbody Body;
        internal readonly Transform Simulated;
        internal readonly float Mass;
        internal Transform Parent;
        internal CharacterJoint Joint;
        internal RagdollJointRange Range;
        private readonly Vector3 center;
        private Pose original;
        private Pose written;
        private bool applied;
        private Vector3 impulse;
        private Vector3 moment;
        private Pose previous;
        private Vector3 velocity;
        private Vector3 angular;

        internal Vector3 WeightedCenter => Target.TransformPoint(center) * Mass;

        /// <summary>준비할 때만 본과 강체를 대응시킵니다.</summary>
        internal RagdollPose(Transform target, Rigidbody body)
        {
            Target = target;
            Body = body;
            Simulated = body.transform;
            Mass = body.mass;
            // 아직 활성화하지 않은 단일 기본 형상은 물리 엔진이 자동 중심을 만들기 전에 형상 중심을 쓴다.
            center = body.centerOfMass;
            if (body.automaticCenterOfMass)
            {
                Collider[] shapes = body.GetComponents<Collider>();
                if (shapes.Length == 1)
                {
                    center = shapes[0] switch
                    {
                        CapsuleCollider capsule => capsule.center,
                        SphereCollider sphere => sphere.center,
                        BoxCollider box => box.center,
                        _ => center
                    };
                }
            }
        }

        /// <summary>비활성 상태에서 본을 먼저 정렬해 물리 관절의 기준 자세를 정합니다.</summary>
        internal void Align()
        {
            Target.GetPositionAndRotation(out Vector3 position, out Quaternion rotation);
            Simulated.SetPositionAndRotation(position, rotation);
            previous = new Pose(position, rotation);
        }

        /// <summary>하체를 지지하는 동안에는 접촉을 제외하고 회전 구동에 필요한 강체만 켭니다.</summary>
        internal void Configure(bool released, bool anchor)
        {
            Body.isKinematic = anchor;
            Body.useGravity = released;
            Body.detectCollisions = released;
            Body.interpolation = RigidbodyInterpolation.Interpolate;
        }

        /// <summary>화면에 보이는 자세와 이전 표본의 차이를 전신 물리 이관에 사용합니다.</summary>
        internal void Measure(float seconds, Vector3 rootVelocity)
        {
            if (seconds <= 0.00001f)
            {
                return;
            }

            Target.GetPositionAndRotation(out Vector3 position, out Quaternion rotation);
            // 루트 이동분은 이관 시 외부에서 한 번만 받는다. 순간이동으로 잘못된 속도가 생기지 않게 한다.
            velocity = Vector3.ClampMagnitude((position - previous.position) / seconds - rootVelocity, 8f);
            Quaternion delta = rotation * Quaternion.Inverse(previous.rotation);
            float scale = (delta.w < 0f ? -2f : 2f) / seconds;
            angular = Vector3.ClampMagnitude(new Vector3(delta.x, delta.y, delta.z) * scale, 14f);
            previous = new Pose(position, rotation);
        }

        /// <summary>질량 중심이 본 피벗에서 벗어난 만큼 회전에 의한 선속도도 더합니다.</summary>
        internal void ApplyVelocity(Vector3 rootVelocity)
        {
            Vector3 linear = rootVelocity + velocity + Vector3.Cross(angular, Body.worldCenterOfMass - Body.position);
            Body.linearVelocity = linear;
            Body.angularVelocity = angular;
        }

        /// <summary>한 틱에 여러 번 맞아도 각 충격의 작용점과 회전 효과를 모두 남깁니다.</summary>
        internal bool TryAccumulate(Vector3 point, Vector3 force)
        {
            Vector3 nextImpulse = impulse + force;
            Vector3 nextMoment = moment + Vector3.Cross(point - Target.position, force);
            // 잘못된 한 건이 앞서 접수한 정상 입력까지 오염시키지 않도록 합산 후 검사한다.
            if (!float.IsFinite(nextImpulse.sqrMagnitude) || !float.IsFinite(nextMoment.sqrMagnitude))
            {
                return false;
            }

            impulse = nextImpulse;
            moment = nextMoment;
            return true;
        }

        /// <summary>월드 충격량과 피벗 기준 각충격량을 시뮬레이션 좌표계와 질량 중심으로 바꿉니다.</summary>
        internal void Flush(Quaternion toSimulation)
        {
            if (impulse.sqrMagnitude + moment.sqrMagnitude == 0f)
            {
                return;
            }

            Vector3 linear = toSimulation * impulse;
            Vector3 lever = Body.worldCenterOfMass - Body.position;
            Body.AddForce(linear, ForceMode.Impulse);
            Body.AddTorque(toSimulation * moment - Vector3.Cross(lever, linear), ForceMode.Impulse);
            impulse = Vector3.zero;
            moment = Vector3.zero;
        }

        /// <summary>기준 자세를 보관하고 물리 회전 또는 전신의 월드 자세를 한 프레임 표시합니다.</summary>
        internal void Apply(bool released, Quaternion offset)
        {
            Target.GetLocalPositionAndRotation(out original.position, out original.rotation);
            if (released)
            {
                Simulated.GetPositionAndRotation(out Vector3 position, out Quaternion rotation);
                Target.SetPositionAndRotation(position, rotation);
            }
            else
            {
                Target.localRotation = original.rotation * offset;
            }

            Target.GetLocalPositionAndRotation(out written.position, out written.rotation);
            applied = true;
        }

        /// <summary>외부 애니메이션이 새로 쓴 값은 보존하며 자신이 덧씌운 자세만 회수합니다.</summary>
        internal void Restore()
        {
            if (applied && Target)
            {
                Target.GetLocalPositionAndRotation(out Vector3 position, out Quaternion rotation);
                if (rotation == written.rotation)
                {
                    Target.localRotation = original.rotation;
                }

                if (position == written.position && position != original.position)
                {
                    Target.localPosition = original.position;
                }
            }

            applied = false;
        }

        /// <summary>취소 또는 풀 반환 시 미처 소비하지 못한 입력과 속도 이력을 폐기합니다.</summary>
        internal void Clear()
        {
            Restore();
            impulse = Vector3.zero;
            moment = Vector3.zero;
            velocity = Vector3.zero;
            angular = Vector3.zero;
        }
    }
}
