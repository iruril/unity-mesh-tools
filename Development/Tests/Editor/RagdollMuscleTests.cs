using System;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MeshTools.Dismemberment.Editor.Tests
{
    /// <summary>두 강체와 표시 본만으로 부분 자세 추종, 충격 수명과 전신 전환을 검사합니다.</summary>
    public sealed class RagdollMuscleTests
    {
        private GameObject actor;
        private GameObject prefab;
        private Transform support;
        private Transform target;
        private RagdollMuscleRig rig;

        /// <summary>지지축이 바뀌어 손이 떨어지거나 표면이 사라지면 하중이 생기지 않습니다.</summary>
        [Test]
        public void BraceRequiresCompressionAtLiveSurface()
        {
            var wall = new GameObject("Wall").AddComponent<BoxCollider>();
            try
            {
                wall.transform.position = Vector3.right;
                Physics.SyncTransforms();
                RagdollSupport hand = HandAtWall(wall);
                rig.Begin();
                hand.Palm -= Vector3.right * .02f;
                Assert.IsFalse(rig.TrySupport(0, hand, .02f, out _));
                hand = HandAtWall(wall);
                hand.FallAxis *= -1f;
                Assert.IsFalse(rig.TrySupport(0, hand, .02f, out _));
                hand = HandAtWall(wall);
                wall.enabled = false;
                Assert.IsFalse(rig.TrySupport(0, hand, .02f, out _));
                wall.enabled = true;
                rig.Release(Vector3.zero);
                Assert.IsFalse(rig.TrySupport(0, hand, .02f, out _));
            }
            finally
            {
                Object.DestroyImmediate(wall.gameObject);
            }
        }

        /// <summary>마찰과 근력 한계를 만족하며 전완과 지지 물체에 반대 방향의 충격을 가합니다.</summary>
        [Test]
        public void BraceRespectsFrictionCapacityAndReactionPair()
        {
            var wall = new GameObject("Wall").AddComponent<BoxCollider>();
            try
            {
                wall.transform.position = Vector3.right;
                var body = wall.gameObject.AddComponent<Rigidbody>();
                body.mass = 30f;
                Physics.SyncTransforms();
                rig.Begin();
                RagdollSupport hand = HandAtWall(wall);
                const float dt = .02f;
                Assert.IsTrue(rig.TrySupport(0, hand, dt, out RagdollReaction reaction));
                Assert.That(reaction.RequiredForce, Is.GreaterThan(hand.MaxForce));
                Assert.That(reaction.Force.magnitude, Is.EqualTo(hand.MaxForce).Within(.001f));
                Assert.That(reaction.Force.x, Is.LessThan(0f));
                Assert.That(reaction.Force.y, Is.Positive);
                Assert.That(reaction.Force.y, Is.LessThanOrEqualTo(-reaction.Force.x * hand.Friction + .001f));
                Assert.That(reaction.BrakingImpulse, Is.Positive);
                rig.Step(dt);
                Rigidbody arm = GameObject.Find("Skeleton (Muscles)").GetComponentInChildren<ConfigurableJoint>()
                    .GetComponent<Rigidbody>();
                Assert.That((arm.GetAccumulatedForce(dt) - reaction.Force).magnitude, Is.LessThan(.001f));
                Assert.That((body.GetAccumulatedForce(dt) + reaction.Force).magnitude, Is.LessThan(.001f));
            }
            finally
            {
                Object.DestroyImmediate(wall.gameObject);
            }
        }

        /// <summary>미끄러운 상판은 수직으로만 받치며 힘이 모자라면 중력 모멘트를 이기지 못합니다.</summary>
        [Test]
        public void RailCanCarryWeightOrBuckleUnderGravity()
        {
            var rail = new GameObject("Rail").AddComponent<BoxCollider>();
            try
            {
                rig.Begin();
                Physics.SyncTransforms();
                RagdollSupport hand = HandAtWall(rail);
                hand.Palm = new Vector3(.35f, .52f, 0f);
                hand.Normal = Vector3.up;
                hand.Pivot = Vector3.left * .22f;
                hand.Friction = 0f;
                Assert.IsTrue(rig.TrySupport(0, hand, .02f, out RagdollReaction weak));
                Assert.That(weak.Force, Is.EqualTo(Vector3.up * hand.MaxForce));
                Assert.That(weak.BrakingImpulse, Is.Negative);
                rig.Stop();
                rig.Begin();
                hand.MaxForce = 50f;
                Assert.IsTrue(rig.TrySupport(0, hand, .02f, out RagdollReaction strong));
                Assert.That(strong.BrakingImpulse, Is.EqualTo(.2f).Within(.001f));
                Assert.That(strong.Force.y, Is.EqualTo(strong.RequiredForce).Within(.001f));
            }
            finally
            {
                Object.DestroyImmediate(rail.gameObject);
            }
        }

        /// <summary>오른쪽 벽을 누르는 손을 구성합니다.</summary>
        private static RagdollSupport HandAtWall(Collider wall)
        {
            return new RagdollSupport
            {
                Surface = wall,
                Palm = new Vector3(.48f, .45f, 0f),
                Normal = Vector3.left,
                Radius = .02f,
                Pivot = Vector3.zero,
                FallAxis = Vector3.back,
                Friction = .3f,
                MaxForce = 5f,
                AngularMomentum = 1f,
                BrakeSeconds = .1f
            };
        }

        /// <summary>표시 본과 원본 래그돌은 분리하고 중간 본이 있는 팔을 구성합니다.</summary>
        [SetUp]
        public void SetUp()
        {
            actor = new GameObject("Actor");
            support = Child(actor.transform, "Chest");
            target = Child(Child(support, "Shoulder"), "Arm");
            prefab = new GameObject("Skeleton");
            var chest = Child(prefab.transform, "Chest").gameObject.AddComponent<Rigidbody>();
            var arm = Child(chest.transform, "Arm").gameObject.AddComponent<Rigidbody>();
            arm.gameObject.AddComponent<SphereCollider>().radius = .08f;
            arm.gameObject.AddComponent<CharacterJoint>().connectedBody = chest;
            rig = new RagdollMuscleRig(prefab, actor.transform, new[] { support, target }, 1);
        }

        /// <summary>부모 아래에 일정한 간격으로 본을 만듭니다.</summary>
        private static Transform Child(Transform parent, string name)
        {
            Transform child = new GameObject(name).transform;
            child.SetParent(parent, false);
            child.localPosition = Vector3.up * .15f;
            return child;
        }

        /// <summary>검증용 골격과 복제본을 모두 회수합니다.</summary>
        [TearDown]
        public void TearDown()
        {
            rig.Dispose();
            Object.DestroyImmediate(prefab);
            Object.DestroyImmediate(actor);
        }

        /// <summary>잘못된 입력과 표시 본의 외부 수정이 원본 프리팹에 영향을 주지 않는지 검사합니다.</summary>
        [Test]
        public void ImpulseRequiresActiveValidBody()
        {
            Assert.IsFalse(rig.TryImpulse(0, target.position, Vector3.right));
            rig.Begin();
            Assert.IsFalse(rig.TryImpulse(1, target.position, Vector3.right));
            Assert.IsFalse(rig.TryImpulse(-1, target.position, Vector3.right));
            Assert.IsFalse(rig.TryImpulse(0, target.position, Vector3.zero));
            Assert.IsFalse(rig.TryImpulse(0, Vector3.positiveInfinity, Vector3.right));
            Assert.IsTrue(rig.TryImpulse(0, target.position, Vector3.right));
            Assert.IsNull(prefab.GetComponentInChildren<ConfigurableJoint>());
        }

        /// <summary>같은 틱의 재피격과 전신 전환이 겹쳐도 정상 입력만 한 번 더해지는지 검사합니다.</summary>
        [Test]
        public void ReleaseCarriesQueuedImpulsesOnce()
        {
            rig.Begin();
            Assert.IsTrue(rig.TryImpulse(0, target.position, Vector3.right));
            Assert.IsFalse(rig.TryImpulse(0, Vector3.one * 1e18f, Vector3.right * 1e8f));
            Assert.IsTrue(rig.TryImpulse(0, target.position, Vector3.back));
            rig.Release(Vector3.zero);
            var body = GameObject.Find("Skeleton (Muscles)").GetComponentInChildren<ConfigurableJoint>()
                .GetComponent<Rigidbody>();
            float dt = Time.fixedDeltaTime;
            rig.Step(dt);
            Vector3 impulse = body.GetAccumulatedForce(dt) * dt;
            Assert.That(Vector3.Distance(impulse, Vector3.right + Vector3.back), Is.LessThan(.001f));
            rig.Step(dt);
            Assert.That(Vector3.Distance(body.GetAccumulatedForce(dt) * dt, impulse), Is.LessThan(.001f));
        }

        /// <summary>구동 설정과 표시 회전을 확인하고 취소 후 원본 및 외부 애니메이션을 보존합니다.</summary>
        [Test]
        public void DriveUsesIndependentBodyAndKeepsExternalPose()
        {
            target.localRotation = Quaternion.Euler(10f, 0f, 0f);
            Quaternion before = target.localRotation;
            rig.Begin();
            rig.SetDrive(0, 30f, 4f, 11f);
            var motor = GameObject.Find("Skeleton (Muscles)").GetComponentInChildren<ConfigurableJoint>();
            Assert.AreEqual(11f, motor.slerpDrive.maximumForce);
            Assert.IsTrue(motor.connectedBody.isKinematic);
            Assert.IsFalse(motor.GetComponent<Rigidbody>().detectCollisions);
            motor.transform.Rotate(0f, 30f, 0f);
            rig.Present(.02f, .5f);
            Assert.That(Quaternion.Angle(before, target.localRotation), Is.EqualTo(15f).Within(.01f));
            rig.RestorePose();
            Assert.That(Quaternion.Angle(target.localRotation, before), Is.LessThan(.05f));
            rig.Present(.02f, 1f);
            Quaternion external = Quaternion.Euler(-21f, 14f, 0f);
            target.localRotation = external;
            rig.Stop();
            Assert.That(Quaternion.Angle(target.localRotation, external), Is.LessThan(.05f));
        }

        /// <summary>전신 이관 후 지지와 모터를 껐다가 같은 골격을 다음 반응에 재사용합니다.</summary>
        [Test]
        public void ReleaseAndReuseResetControl()
        {
            rig.Begin();
            rig.SetDrive(0, 55f, 4f, 30f);
            var motor = GameObject.Find("Skeleton (Muscles)").GetComponentInChildren<ConfigurableJoint>();
            rig.Release(Vector3.forward);
            Assert.IsTrue(rig.IsReleased);
            Assert.IsFalse(motor.connectedBody.isKinematic);
            Assert.IsTrue(motor.connectedBody.detectCollisions);
            Assert.AreEqual(0f, motor.slerpDrive.maximumForce);
            rig.Stop();
            Assert.IsFalse(rig.IsActive);
            Assert.IsFalse(motor.gameObject.activeInHierarchy);
            rig.Begin();
            Assert.IsFalse(rig.IsReleased);
            Assert.IsTrue(motor.gameObject.activeInHierarchy);
            Assert.IsTrue(motor.connectedBody.isKinematic);
        }

        /// <summary>비활성 강체가 보존하던 속도가 다음 피격까지 남지 않도록 검사합니다.</summary>
        [Test]
        public void NewReactionClearsVelocityAndRepeatedHitPreservesIt()
        {
            rig.Begin();
            var body = GameObject.Find("Skeleton (Muscles)").GetComponentInChildren<ConfigurableJoint>()
                .GetComponent<Rigidbody>();
            body.angularVelocity = Vector3.up * 4f;
            body.linearVelocity = Vector3.back * 2f;
            rig.Begin();
            Assert.That(body.angularVelocity.y, Is.EqualTo(4f).Within(.001f));
            rig.Stop();
            rig.Begin();
            Assert.That(body.angularVelocity.sqrMagnitude, Is.LessThan(1e-6f));
            Assert.That(body.linearVelocity.sqrMagnitude, Is.LessThan(1e-6f));
        }

        /// <summary>미리 접힌 관절은 남은 각도만 사용하고, 다시 시작해도 이전 보정이 누적되지 않습니다.</summary>
        [Test]
        public void RebaseAccountsForExistingBend()
        {
            rig.Dispose();
            CharacterJoint source = prefab.GetComponentInChildren<CharacterJoint>();
            source.lowTwistLimit = new SoftJointLimit { limit = -120f };
            source.highTwistLimit = new SoftJointLimit { limit = 0f };
            Transform tip = Child(target, "Hand");
            target.localRotation = Quaternion.Euler(70f, 0f, 0f);
            rig = new RagdollMuscleRig(prefab, actor.transform, new[] { support, target }, 1);
            Assert.Throws<ArgumentException>(() => rig.UseRestLimits(0, support));
            rig.UseRestLimits(0, tip);
            rig.Begin();
            CharacterJoint copy = GameObject.Find("Skeleton (Muscles)").GetComponentInChildren<CharacterJoint>();
            Assert.AreEqual(-50f, copy.lowTwistLimit.limit, .01f);
            Assert.AreEqual(70f, copy.highTwistLimit.limit, .01f);
            rig.Release(Vector3.zero);
            Assert.AreEqual(-50f, copy.lowTwistLimit.limit, .01f);
            rig.Stop();
            target.localRotation = Quaternion.identity;
            rig.Begin();
            Assert.AreEqual(-120f, copy.lowTwistLimit.limit, .01f);
            Assert.AreEqual(-120f, source.lowTwistLimit.limit, .01f);
        }

        /// <summary>표시 자세의 질량 중심은 동작하지 않는 본도 포함하고 이동과 회전을 따릅니다.</summary>
        [Test]
        public void CenterUsesWeightedShapeOffsets()
        {
            rig.Dispose();
            prefab.GetComponentInChildren<Rigidbody>().mass = 3f;
            prefab.GetComponentInChildren<SphereCollider>().center = Vector3.right * .08f;
            rig = new RagdollMuscleRig(prefab, actor.transform, new[] { support, target }, 1);
            Assert.AreEqual(4f, rig.TotalMass, .001f);
            actor.transform.SetPositionAndRotation(Vector3.left * 3f, Quaternion.Euler(0, 65f, 0));
            target.localRotation = Quaternion.Euler(0f, 0f, 40f);
            Vector3 expected = (support.position * 3f + target.TransformPoint(.08f, 0, 0)) / 4f;
            Assert.Less(Vector3.Distance(expected, rig.CenterOfMass), .0001f);
        }

        /// <summary>골반만 안정된 상태와 후속 충격을 구별하고 외부 충돌체는 계속 검출합니다.</summary>
        [Test]
        public void SettledChecksRequestedBodiesAndPendingImpulse()
        {
            rig.Begin();
            Assert.IsFalse(rig.IsSettled(1, 1f, 1f));
            rig.Release(Vector3.zero);
            var shape = GameObject.Find("Skeleton (Muscles)").GetComponentInChildren<SphereCollider>();
            Assert.IsTrue(rig.Owns(shape));
            Assert.IsFalse(rig.Owns(prefab.GetComponentInChildren<SphereCollider>()));
            Assert.IsFalse(rig.Owns(null));
            Assert.IsFalse(rig.IsSettled(3, 1f, 1f));
            Assert.IsTrue(rig.IsSettled(2, .1f, 1f));
            shape.attachedRigidbody.linearVelocity = Vector3.up;
            Assert.IsTrue(rig.IsSettled(1, .1f, 1f));
            Assert.IsFalse(rig.IsSettled(2, .1f, 1f));
            shape.attachedRigidbody.linearVelocity = Vector3.zero;
            shape.attachedRigidbody.angularVelocity = Vector3.up * 2f;
            Assert.IsFalse(rig.IsSettled(2, .1f, 1f));
            Assert.IsTrue(rig.TryImpulse(0, target.position, Vector3.forward));
            Assert.IsFalse(rig.IsSettled(1, .1f, 1f));
            rig.Stop();
            Assert.IsFalse(rig.IsSettled(1, .1f, 1f));
        }

        /// <summary>루트가 이동한 뒤에도 새로 켠 관절은 물리 부모를 기준으로 붙고 반대쪽은 꺼져 있습니다.</summary>
        [Test]
        public void OptionalChainActivatesOnDemandAndResetsOnReuse()
        {
            rig.Dispose();
            var hip = prefab.transform.Find("Chest");
            var leg = Child(hip, "Leg").gameObject.AddComponent<Rigidbody>();
            leg.gameObject.AddComponent<CharacterJoint>().connectedBody = hip.GetComponent<Rigidbody>();
            var shin = Child(leg.transform, "Shin").gameObject.AddComponent<Rigidbody>();
            shin.gameObject.AddComponent<CharacterJoint>().connectedBody = leg;
            var other = Child(hip, "Other").gameObject.AddComponent<Rigidbody>();
            other.gameObject.AddComponent<CharacterJoint>().connectedBody = hip.GetComponent<Rigidbody>();
            var upper = Child(support, "Leg");
            var lower = Child(upper, "Shin");
            var sources = new[] { support, target, upper, lower, Child(support, "Other") };
            rig = new RagdollMuscleRig(prefab, actor.transform, sources, 1, 4);
            Assert.IsFalse(rig.TryEnableMuscle(2));
            rig.Begin();
            Assert.IsTrue(rig.IsDriven(0));
            Assert.IsFalse(rig.TryImpulse(2, lower.position, Vector3.right));
            Assert.IsFalse(rig.TryEnableMuscle(-1));
            Assert.IsFalse(rig.TryEnableMuscle(4));
            actor.transform.SetPositionAndRotation(Vector3.forward * 6f, Quaternion.Euler(0f, 72f, 0f));
            Assert.IsTrue(rig.TryEnableMuscle(2));
            Assert.IsTrue(rig.IsDriven(1));
            Assert.IsTrue(rig.IsDriven(2));
            Assert.IsFalse(rig.IsDriven(3));
            var clone = GameObject.Find("Skeleton (Muscles)").transform.Find("Skeleton(Clone)/Chest/Leg/Shin");
            Assert.Less(Vector3.Distance(shin.position, clone.position), .001f);
            Assert.IsTrue(rig.TryImpulse(2, lower.position, Vector3.right));
            Assert.IsTrue(rig.TryEnableMuscle(2));
            rig.Step(.02f);
            Assert.Greater(clone.GetComponent<Rigidbody>().GetAccumulatedForce(.02f).magnitude, 1f);
            rig.Release(Vector3.zero);
            Assert.IsFalse(rig.TryEnableMuscle(3));
            Assert.IsTrue(rig.TryImpulse(3, sources[4].position, Vector3.up));
            rig.Stop();
            rig.Begin();
            Assert.IsFalse(rig.IsDriven(2));
            Assert.IsFalse(clone.gameObject.activeInHierarchy);
        }

        /// <summary>구동은 유지하면서 표시한 관절의 보정만 제한하고 재사용 때 초기화합니다.</summary>
        [Test]
        public void PoseWeightDoesNotMutePhysicsOrLeakAcrossReactions()
        {
            rig.Begin();
            var arm = GameObject.Find("Skeleton (Muscles)").GetComponentInChildren<ConfigurableJoint>().transform;
            arm.Rotate(0f, 30f, 0f);
            rig.SetPoseWeight(0, 0f);
            rig.Present(.02f, 1f);
            Assert.Less(Quaternion.Angle(Quaternion.identity, target.localRotation), .05f);
            Assert.IsTrue(rig.TryImpulse(0, target.position, Vector3.left));
            rig.SetPoseWeight(0, 1f, 6f);
            rig.Present(.02f, 1f);
            Assert.That(Quaternion.Angle(Quaternion.identity, target.localRotation), Is.EqualTo(6f).Within(.05f));
            rig.SetPoseWeight(0, .5f);
            rig.Present(.02f, 1f);
            Assert.That(Quaternion.Angle(Quaternion.identity, target.localRotation), Is.EqualTo(15f).Within(.05f));
            rig.Stop();
            rig.Begin();
            arm.Rotate(0f, 30f, 0f);
            rig.Present(.02f, 1f);
            Assert.That(Quaternion.Angle(Quaternion.identity, target.localRotation), Is.EqualTo(30f).Within(.05f));
        }

        /// <summary>잘못 연결된 리그의 생성에 실패해도 임시 루트를 남기지 않습니다.</summary>
        [Test]
        public void BadMappingLeavesNoRoot()
        {
            int count = actor.scene.rootCount;
            Assert.Throws<ArgumentException>(() =>
                new RagdollMuscleRig(prefab, actor.transform, new[] { target, support }, 1));
            Assert.AreEqual(count, actor.scene.rootCount);
        }
    }
}
