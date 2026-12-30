using UnityEngine;

namespace MeshTools.Dismemberment
{
    /// <summary>한 접점이 지지축에서 감당해야 하는 하중입니다. 위치와 방향은 월드 공간입니다.</summary>
    public struct RagdollSupport
    {
        public Collider Surface;
        public Vector3 Palm;
        public Vector3 Normal;
        public float Radius;
        public float Friction;
        public float MaxForce;
        public Vector3 Pivot;
        public Vector3 FallAxis;
        public float AngularMomentum;
        public float BrakeSeconds;
    }

    /// <summary>부분 구동에 적용한 반력(N)과 무게에 의한 회전을 제외한 순 제동 각충격량(N·m·s)입니다.</summary>
    public readonly struct RagdollReaction
    {
        public readonly Vector3 Point;
        public readonly Vector3 Force;
        public readonly float RequiredForce;
        public readonly float BrakingImpulse;

        /// <summary>요구 힘과 이번 틱에 전달한 힘을 구분해서 저장합니다.</summary>
        internal RagdollReaction(Vector3 point, Vector3 force, float requiredForce, float brakingImpulse)
        {
            Point = point;
            Force = force;
            RequiredForce = requiredForce;
            BrakingImpulse = brakingImpulse;
        }
    }

    public sealed partial class RagdollMuscleRig
    {
        /// <summary>
        /// Step 직전 실제 접점에서 한 방향으로만 누를 수 있는 제동 충격을 구동 관절에 예약합니다.
        /// 반력은 충돌 콜백 측정값이 아니라 지지축 주위의 각운동량을 푸는 제약식의 결과입니다.
        /// </summary>
        public bool TrySupport(int index, in RagdollSupport contact, float seconds, out RagdollReaction reaction)
        {
            reaction = default;
            Collider surface = contact.Surface;
            if (!IsDriven(index) || !surface || !surface.enabled || !surface.gameObject.activeInHierarchy
                || surface.isTrigger || Owns(surface) || surface.transform.IsChildOf(actor)
                || !(seconds > 0f && contact.Radius > 0f && contact.MaxForce > 0f && contact.Friction >= 0f)
                || !(contact.BrakeSeconds > 0f && contact.AngularMomentum >= 0f)
                || !float.IsFinite(seconds + contact.BrakeSeconds + contact.AngularMomentum
                    + contact.Radius + contact.MaxForce + contact.Friction)
                || !float.IsFinite(contact.Palm.sqrMagnitude + contact.Pivot.sqrMagnitude
                    + contact.Normal.sqrMagnitude + contact.FallAxis.sqrMagnitude))
            {
                return false;
            }

            // 타깃 위치만으로는 힘을 낼 수 없습니다. 현재 손바닥부터 장갑 두께 안의 같은 면을 재검사합니다.
            Vector3 normal = contact.Normal.normalized;
            Vector3 axis = contact.FallAxis.normalized;
            if (normal == Vector3.zero || axis == Vector3.zero
                || !surface.Raycast(new Ray(contact.Palm, -normal), out RaycastHit hit, contact.Radius + .001f)
                || Vector3.Dot(hit.normal, normal) < .95f)
            {
                return false;
            }

            // 축의 양의 회전으로 접점이 표면을 누르는 경우만 허용합니다. 접선을 마찰 원뿔 안으로 제한합니다.
            Vector3 resistance = Vector3.Cross(hit.point - contact.Pivot, axis);
            float compression = Vector3.Dot(resistance, hit.normal);
            if (compression <= .001f)
            {
                return false;
            }
            float friction = contact.Friction;
            if (surface.sharedMaterial)
            {
                friction = Mathf.Min(friction, surface.sharedMaterial.staticFriction);
            }
            Vector3 tangent = resistance - hit.normal * compression;
            Vector3 direction = (hit.normal + Vector3.ClampMagnitude(tangent / compression, friction)).normalized;
            float leverage = Vector3.Dot(resistance, direction);
            Vector3 radius = CenterOfMass - contact.Pivot;
            float inertia = TotalMass * Vector3.Cross(axis, radius).sqrMagnitude;
            if (!(inertia > .001f))
            {
                return false;
            }

            // 무게중심이 발판 바깥일 때에는 먼저 중력 모멘트를 받아야 남은 힘이 제동에 쓰입니다.
            float gravity = TotalMass * Mathf.Max(0f, Vector3.Dot(axis, Vector3.Cross(radius, Physics.gravity)));
            float moment = gravity + contact.AngularMomentum / Mathf.Max(seconds, contact.BrakeSeconds);
            float required = moment / leverage;
            float force = Mathf.Min(required, contact.MaxForce);
            Rigidbody body = surface.attachedRigidbody;
            if (body)
            {
                // 멀어지는 발판이나 가벼운 물체에서 무한한 지지력을 얻지 않도록 상대속도와 유효질량을 풉니다.
                float inverseMass = leverage * leverage / inertia;
                float closing = (contact.AngularMomentum + gravity * seconds) * leverage / inertia
                    + Vector3.Dot(body.GetPointVelocity(hit.point), direction);
                if (!body.isKinematic)
                {
                    inverseMass += InversePointMass(body, hit.point, direction);
                }
                force = Mathf.Min(force, closing / (inverseMass * seconds));
            }

            Vector3 impulse = direction * (force * seconds);
            if (!(force > 0f) || !float.IsFinite(required) || !TryImpulse(index, hit.point, impulse))
            {
                return false;
            }
            if (body && !body.isKinematic)
            {
                body.AddForceAtPosition(-impulse, hit.point, ForceMode.Impulse);
            }
            float net = (force * leverage - gravity) * seconds;
            reaction = new RagdollReaction(hit.point, direction * force, required, net);
            return true;
        }

        /// <summary>가동 물체의 질량 중심에서 벗어난 접점에 대해 병진과 회전의 역유효질량을 합산합니다.</summary>
        private static float InversePointMass(Rigidbody body, Vector3 point, Vector3 direction)
        {
            Quaternion frame = body.rotation * body.inertiaTensorRotation;
            Vector3 r = Quaternion.Inverse(frame) * Vector3.Cross(point - body.worldCenterOfMass, direction);
            Vector3 tensor = body.inertiaTensor;
            float value = 1f / body.mass;
            for (int i = 0; i < 3; i++)
            {
                if (tensor[i] > 0f)
                {
                    value += r[i] * r[i] / tensor[i];
                }
            }
            return value;
        }
    }
}
