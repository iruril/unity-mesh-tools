using System;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MeshTools.Dismemberment
{
    /// <summary>표시용 골격과 분리된 래그돌 한 벌로 부분 자세 추종과 전신 물리 이관을 처리합니다.</summary>
    public sealed partial class RagdollMuscleRig : IDisposable
    {
        private readonly GameObject root;
        private readonly RagdollPose[] bones;
        private readonly RagdollMuscle[] muscles;
        private readonly int drivenCount;
        private readonly Transform actor;
        private Quaternion support;
        private Vector3 lastRoot;
        private bool presented;
        private bool pendingImpulse;

        public bool IsActive { get; private set; }

        public bool IsReleased { get; private set; }

        /// <summary>지지 본과 전신 전환에만 사용하는 본까지 포함한 총 질량(kg)입니다.</summary>
        public float TotalMass { get; private set; }

        /// <summary>현재 화면에 표시된 각 본의 질량 중심을 월드 좌표(m)로 합산합니다.</summary>
        public Vector3 CenterOfMass
        {
            get
            {
                Vector3 weighted = Vector3.zero;
                foreach (RagdollPose bone in bones)
                {
                    weighted += bone.WeightedCenter;
                }

                return weighted / TotalMass;
            }
        }

        /// <summary>이 리그의 복제본에 속한 충돌체를 지면 및 여유 공간 검사에서 제외할 때 사용합니다.</summary>
        public bool Owns(Collider collider)
        {
            return root && collider && collider.transform.IsChildOf(root.transform);
        }

        /// <summary>전신 전환 후 앞쪽 본들의 속도가 지정한 선속도(m/s)와 각속도(rad/s) 이내인지 검사합니다.</summary>
        public bool IsSettled(int count, float maxSpeed, float maxAngularSpeed)
        {
            if (!IsReleased || pendingImpulse || count < 1 || count > bones.Length
                || !(maxSpeed >= 0f) || !(maxAngularSpeed >= 0f))
            {
                return false;
            }

            // 호출자가 지정한 지지 본부터 검사해 손끝의 미세한 잔진동과 몸통의 이동을 구분한다.
            float speedSquared = maxSpeed * maxSpeed;
            float angularSquared = maxAngularSpeed * maxAngularSpeed;
            for (int i = 0; i < count; i++)
            {
                Rigidbody body = bones[i].Body;
                if (body.linearVelocity.sqrMagnitude > speedSquared
                    || body.angularVelocity.sqrMagnitude > angularSquared)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>루트와 지지 본, 구동 본, 나머지 본 순으로 연결합니다. 배열의 첫 원소는 지지 본입니다.</summary>
        public RagdollMuscleRig(GameObject prefab, Transform actor, Transform[] sources, int drivenCount)
            : this(prefab, actor, sources, drivenCount, drivenCount)
        {
        }

        /// <summary>부분 구동에 쓸 최대 관절 수를 미리 예약하고 기본 관절만 활성화합니다.</summary>
        public RagdollMuscleRig(GameObject prefab, Transform actor, Transform[] sources, int drivenCount, int capacity)
        {
            if (!prefab || !actor || sources == null || drivenCount < 1
                || capacity < drivenCount || capacity >= sources.Length)
            {
                throw new ArgumentException("물리 리그와 표시 루트, 지지 본 및 구동 본 목록을 확인하세요.");
            }

            this.actor = actor;
            bones = new RagdollPose[sources.Length];
            this.drivenCount = drivenCount;
            muscles = new RagdollMuscle[capacity];
            // 비활성 부모 아래에서 생성해 표시 메시와 캐릭터 캡슐이 한 순간도 이중으로 등장하지 않게 합니다.
            root = new GameObject(prefab.name + " (Muscles)");
            root.SetActive(false);
            try
            {
                if (root.scene != actor.gameObject.scene)
                {
                    SceneManager.MoveGameObjectToScene(root, actor.gameObject.scene);
                }

                GameObject instance = Object.Instantiate(prefab, root.transform, false);
                instance.SetActive(true);
                foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>(true))
                {
                    renderer.enabled = false;
                }

                foreach (Animator animator in instance.GetComponentsInChildren<Animator>(true))
                {
                    animator.enabled = false;
                }

                Bind(instance.GetComponentsInChildren<Rigidbody>(true), sources);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>강체 이름과 부모 순서를 검증한 뒤 캐릭터 관절에 회전 모터를 연결합니다.</summary>
        private void Bind(Rigidbody[] bodies, Transform[] sources)
        {
            if (bodies.Length != sources.Length)
            {
                throw new ArgumentException("본 목록에 래그돌의 모든 강체가 있어야 합니다.");
            }

            for (int i = 0; i < bones.Length; i++)
            {
                Transform target = sources[i];
                if (!target || !target.IsChildOf(actor))
                {
                    throw new ArgumentException("표시 루트 아래의 본을 순서대로 지정하세요.");
                }

                Rigidbody body = null;
                string name = target.name;
                for (int j = 0; j < bodies.Length; j++)
                {
                    if (bodies[j] && bodies[j].name == name)
                    {
                        body = bodies[j];
                        bodies[j] = null;
                        break;
                    }
                }

                if (!body)
                {
                    throw new ArgumentException($"래그돌에서 대응 강체를 찾을 수 없습니다. {name}");
                }

                bones[i] = new RagdollPose(target, body);
                TotalMass += bones[i].Mass;
                if (i == 0)
                {
                    continue;
                }

                CharacterJoint joint = body.GetComponent<CharacterJoint>();
                int parent = i - 1;
                while (parent >= 0 && joint && bones[parent].Body != joint.connectedBody)
                {
                    parent--;
                }

                if (!joint || parent < 0 || !target.IsChildOf(bones[parent].Target))
                {
                    throw new ArgumentException($"부모 강체와 표시 본을 먼저 지정하세요. {name}");
                }

                bones[i].Joint = joint;
                bones[i].Parent = bones[parent].Target;
                if (i <= muscles.Length)
                {
                    muscles[i - 1] = new RagdollMuscle(body, joint.connectedBody, target,
                        bones[parent].Target, parent - 1);
                }
            }
        }

        /// <summary>구동 순번의 관절을 원본 한계에 맞춥니다. 한쪽으로 접히는 관절은 끝 본을 지정합니다.</summary>
        public void UseRestLimits(int index, Transform tip = null)
        {
            if (IsActive)
            {
                throw new InvalidOperationException("구동하기 전에 관절 한계를 설정하세요.");
            }

            if (index < 0 || index >= bones.Length - 1)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            RagdollPose pose = bones[index + 1];
            if (tip && (tip == pose.Target || !tip.IsChildOf(pose.Target)))
            {
                throw new ArgumentException("관절의 하위 끝 본을 지정하세요.", nameof(tip));
            }

            pose.Range = new RagdollJointRange(pose.Joint, pose.Parent, pose.Target, tip);
        }

        /// <summary>현재 자세를 기준으로 지지 본을 고정합니다. 재피격 시에는 기존 물리 상태를 계속 사용합니다.</summary>
        public void Begin()
        {
            if (IsActive)
            {
                return;
            }

            support = bones[0].Target.rotation;
            lastRoot = actor.position;
            Activate(false);
            // 비활성화만으로는 PhysX가 보존한 속도가 지워지지 않습니다. 초기화한 속도를 다시 기록합니다.
            for (int i = 0; i < drivenCount; i++)
            {
                bones[i + 1].ApplyVelocity(Vector3.zero);
                muscles[i].Begin();
            }
        }

        /// <summary>지지 중 실제로 구동하고 있는 관절인지 확인합니다. 지지 본 다음이 0입니다.</summary>
        public bool IsDriven(int index)
        {
            return IsActive && !IsReleased && (uint)index < (uint)muscles.Length && muscles[index].Active;
        }

        /// <summary>필요한 부모부터 예약 관절을 켭니다. 기존 관절의 속도와 대기 충격은 유지합니다.</summary>
        public bool TryEnableMuscle(int index)
        {
            if (!IsActive || IsReleased || (uint)index >= (uint)muscles.Length)
            {
                return false;
            }

            RagdollMuscle muscle = muscles[index];
            if (muscle.Active)
            {
                return true;
            }

            int parentIndex = muscle.ParentIndex;
            if (parentIndex >= 0 && !TryEnableMuscle(parentIndex))
            {
                return false;
            }

            // 표시 루트는 이동하지만 지지 강체는 제자리에 남습니다. 현재 물리 부모 기준으로 새 관절을 붙입니다.
            RagdollPose parent = bones[parentIndex + 1];
            RagdollPose bone = bones[index + 1];
            Quaternion frame = parent.Simulated.rotation * Quaternion.Inverse(parent.Target.rotation);
            Vector3 offset = frame * (bone.Target.position - parent.Target.position);
            bone.Simulated.SetPositionAndRotation(parent.Simulated.position + offset, frame * bone.Target.rotation);
            bone.Range?.Rebase();
            bone.Configure(false, false);
            bone.Body.gameObject.SetActive(true);
            bone.Body.linearVelocity = parent.Body.GetPointVelocity(bone.Body.worldCenterOfMass);
            bone.Body.angularVelocity = parent.Body.angularVelocity;
            muscle.Begin();
            return true;
        }

        /// <summary>부분 물리 회전의 표시 비중을 지정합니다. 0이어도 충격, 근육과 표시 속도 측정은 유지합니다.</summary>
        public void SetPoseWeight(int index, float weight, float maxAngle = 180f)
        {
            if (!float.IsFinite(weight))
            {
                throw new ArgumentOutOfRangeException(nameof(weight));
            }

            if (!float.IsFinite(maxAngle))
            {
                throw new ArgumentOutOfRangeException(nameof(maxAngle));
            }

            muscles[index].Weight = Mathf.Clamp01(weight);
            muscles[index].MaxAngle = Mathf.Clamp(maxAngle, 0f, 180f);
        }

        /// <summary>구동 본 순번은 0부터 시작하며 지지 본은 제외합니다. 토크 단위는 N·m입니다.</summary>
        public void SetDrive(int index, float stiffness, float damping, float torqueLimit)
        {
            if (IsReleased)
            {
                return;
            }

            if (!float.IsFinite(stiffness) || !float.IsFinite(damping) || !float.IsFinite(torqueLimit))
            {
                throw new ArgumentException("관절 설정에는 유한한 수를 지정하세요.");
            }

            muscles[index].SetDrive(new JointDrive
            {
                positionSpring = Mathf.Max(0f, stiffness),
                positionDamper = Mathf.Max(0f, damping),
                maximumForce = Mathf.Max(0f, torqueLimit)
            });
        }

        /// <summary>월드 작용점과 충격량(N·s)을 기록합니다. 지지 중에는 구동하는 본만 피격할 수 있습니다.</summary>
        public bool TryImpulse(int index, Vector3 point, Vector3 impulse)
        {
            if (!IsActive || index < 0 || index >= bones.Length - 1 || (!IsReleased && !IsDriven(index))
                || !float.IsFinite(impulse.sqrMagnitude) || impulse.sqrMagnitude <= 0f
                || !bones[index + 1].TryAccumulate(point, impulse))
            {
                return false;
            }

            pendingImpulse = true;
            return true;
        }

        /// <summary>고정 틱 직전에 모터와 누적 입력을 갱신합니다. 지지 중에는 루트 이동을 이중 적용하지 않습니다.</summary>
        public void Step(float seconds)
        {
            if (!IsActive)
            {
                return;
            }

            if (!IsReleased)
            {
                foreach (RagdollMuscle muscle in muscles)
                {
                    if (muscle.Active)
                    {
                        muscle.Drive(seconds);
                    }
                }
            }

            // 전신 이관 직전 예약된 입력도 한 번만 전달한다. 평소에는 좌표 변환과 강체 순회를 건너뛴다.
            if (!pendingImpulse)
            {
                return;
            }

            pendingImpulse = false;
            Quaternion frame = IsReleased ? Quaternion.identity : support * Quaternion.Inverse(bones[0].Target.rotation);
            int count = IsReleased ? bones.Length : muscles.Length + 1;
            for (int i = 1; i < count; i++)
            {
                bones[i].Flush(frame);
            }
        }

        /// <summary>이전 표시 결과를 제거합니다. 애니메이션 평가 전 또는 취소 시 호출합니다.</summary>
        public void RestorePose()
        {
            if (!presented)
            {
                return;
            }

            int count = IsReleased ? bones.Length : muscles.Length + 1;
            for (int i = IsReleased ? 0 : 1; i < count; i++)
            {
                bones[i].Restore();
            }

            presented = false;
        }

        /// <summary>기준 자세를 전부 읽은 후 부모부터 표시합니다. 부분 반응은 회전만 보정합니다.</summary>
        public void Present(float seconds, float weight)
        {
            if (!IsActive)
            {
                return;
            }

            RestorePose();
            presented = true;
            if (IsReleased)
            {
                foreach (RagdollPose bone in bones)
                {
                    bone.Apply(true, Quaternion.identity);
                }

                return;
            }

            foreach (RagdollMuscle muscle in muscles)
            {
                if (muscle.Active)
                {
                    muscle.Sample(seconds);
                }
            }

            weight = Mathf.Clamp01(weight);
            for (int i = 0; i < muscles.Length; i++)
            {
                RagdollMuscle muscle = muscles[i];
                if (muscle.Active && muscle.Weight > 0f)
                {
                    bones[i + 1].Apply(false, muscle.Offset(weight * muscle.Weight));
                }
            }

            Vector3 rootVelocity = seconds > 0.00001f ? (actor.position - lastRoot) / seconds : Vector3.zero;
            lastRoot = actor.position;
            foreach (RagdollPose bone in bones)
            {
                bone.Measure(seconds, rootVelocity);
            }
        }

        /// <summary>현재 표시 자세와 속도를 유지한 채 중력과 접촉을 켜고 전신을 물리에 맡깁니다.</summary>
        public void Release(Vector3 velocity)
        {
            if (IsReleased)
            {
                return;
            }

            if (!float.IsFinite(velocity.sqrMagnitude))
            {
                throw new ArgumentOutOfRangeException(nameof(velocity));
            }

            // 기준 자세를 다시 읽기 전에 지금 보이는 관절로 물리 골격을 정렬합니다.
            root.SetActive(false);
            foreach (RagdollMuscle muscle in muscles)
            {
                muscle.SetDrive(default);
            }

            Activate(true);
            foreach (RagdollPose bone in bones)
            {
                bone.ApplyVelocity(velocity);
            }
        }

        /// <summary>꺼진 상태에서 자세와 충돌을 준비하고 전체 강체를 한 번에 물리 공간에 넣습니다.</summary>
        private void Activate(bool released)
        {
            for (int i = 0; i < bones.Length; i++)
            {
                RagdollPose bone = bones[i];
                bone.Body.gameObject.SetActive(released || i <= drivenCount);
                if (released || i <= drivenCount)
                {
                    bone.Range?.Rebase();
                }

                bone.Align();
                bone.Configure(released, !released && i == 0);
            }

            root.SetActive(true);
            IsReleased = released;
            IsActive = true;
        }

        /// <summary>복제본을 보존하고 이번 반응의 표시 자세, 힘, 속도 이력을 지웁니다.</summary>
        public void Stop()
        {
            if (!IsActive)
            {
                return;
            }

            if (root)
            {
                root.SetActive(false);
            }

            foreach (RagdollPose bone in bones)
            {
                bone.Clear();
            }

            for (int i = drivenCount; i < muscles.Length; i++)
            {
                muscles[i].Active = false;
            }

            pendingImpulse = false;
            presented = false;
            IsActive = false;
            IsReleased = false;
        }

        /// <summary>표시 캐릭터의 수명이 끝나면 별도 씬 루트로 생성한 물리 골격도 정리합니다.</summary>
        public void Dispose()
        {
            Stop();
            if (!root)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Object.Destroy(root);
            }
            else
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
