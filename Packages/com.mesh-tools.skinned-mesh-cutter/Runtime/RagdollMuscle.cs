using UnityEngine;

namespace MeshTools.Dismemberment
{
    /// <summary>기존 관절의 가동 한계는 유지하고 두 강체 사이의 회전만 구동합니다.</summary>
    internal sealed class RagdollMuscle
    {
        private readonly ConfigurableJoint motor;
        private readonly Transform target;
        private readonly Transform parentTarget;
        private readonly Transform simulated;
        private readonly Transform parentSimulated;
        private Quaternion reference;
        private Quaternion desired;
        private Vector3 targetSpeed;
        private float speedTime;

        internal int ParentIndex { get; }
        internal bool Active { get; set; }
        internal float Weight { get; set; }
        internal float MaxAngle { get; set; }

        /// <summary>기존 관절과 힘을 겨루지 않도록 위치와 회전 제한이 없는 모터를 한 번 연결합니다.</summary>
        internal RagdollMuscle(Rigidbody body, Rigidbody parent, Transform source, Transform parentSource,
            int parentIndex)
        {
            ParentIndex = parentIndex;
            target = source;
            parentTarget = parentSource;
            simulated = body.transform;
            parentSimulated = parent.transform;
            motor = body.gameObject.AddComponent<ConfigurableJoint>();
            motor.xMotion = ConfigurableJointMotion.Free;
            motor.yMotion = ConfigurableJointMotion.Free;
            motor.zMotion = ConfigurableJointMotion.Free;
            motor.angularXMotion = ConfigurableJointMotion.Free;
            motor.angularYMotion = ConfigurableJointMotion.Free;
            motor.angularZMotion = ConfigurableJointMotion.Free;
            motor.rotationDriveMode = RotationDriveMode.Slerp;
            motor.enablePreprocessing = false;
            motor.connectedBody = parent;
        }

        /// <summary>복제 골격을 켜는 시점의 상대 회전을 이번 구동의 기준으로 저장합니다.</summary>
        internal void Begin()
        {
            desired = Quaternion.Inverse(parentTarget.rotation) * target.rotation;
            reference = desired;
            Active = true;
            Weight = 1f;
            MaxAngle = 180f;
            targetSpeed = Vector3.zero;
            speedTime = 0f;
            motor.targetRotation = Quaternion.identity;
            motor.targetAngularVelocity = Vector3.zero;
        }

        /// <summary>솔버가 두 강체에 반대 방향으로 가할 비례·미분 토크와 상한을 설정합니다.</summary>
        internal void SetDrive(JointDrive drive)
        {
            motor.slerpDrive = drive;
        }

        /// <summary>애니메이션의 두 표본에서 목표 각속도를 구하고 다음 물리 틱에만 사용합니다.</summary>
        internal void Sample(float seconds)
        {
            Quaternion rotation = Quaternion.Inverse(parentTarget.rotation) * target.rotation;
            if (seconds > 0.00001f)
            {
                // 역방향 상대 회전이 모터의 목표다. 부호가 바뀐 같은 쿼터니언은 짧은 호로 통일한다.
                Quaternion step = Quaternion.Inverse(rotation) * desired;
                float scale = (step.w < 0f ? -2f : 2f) / seconds;
                targetSpeed = Vector3.ClampMagnitude(new Vector3(step.x, step.y, step.z) * scale, 12f);
                speedTime = seconds;
            }

            desired = rotation;
        }

        /// <summary>각도 오차와 각속도 오차를 물리 솔버가 같은 틱에 풀도록 전달합니다.</summary>
        internal void Drive(float seconds)
        {
            motor.targetRotation = Quaternion.Inverse(desired) * reference;
            motor.targetAngularVelocity = speedTime > 0f ? targetSpeed : Vector3.zero;
            speedTime -= seconds;
        }

        /// <summary>중간에 쇄골 등 다른 본이 있어도 부모 강체에 대한 상대 오차만 표시합니다.</summary>
        internal Quaternion Offset(float weight)
        {
            Quaternion relative = Quaternion.Inverse(parentSimulated.rotation) * simulated.rotation;
            Quaternion offset = Quaternion.Inverse(desired) * relative;
            if (MaxAngle < 180f)
            {
                // 혼합 후 각도를 제한해 접지나 그립처럼 위치 오차가 작은 경우에도 물리 계산을 유지합니다.
                float angle = Quaternion.Angle(Quaternion.identity, offset);
                if (angle * weight > MaxAngle)
                {
                    weight = MaxAngle / angle;
                }
            }

            return Quaternion.SlerpUnclamped(Quaternion.identity, offset, weight);
        }
    }
}
