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
#if UNITY_6000_0_OR_NEWER
            body.linearVelocity = Vector3.back * 2f;
#else
            body.velocity = Vector3.back * 2f;
#endif
            rig.Begin();
            Assert.That(body.angularVelocity.y, Is.EqualTo(4f).Within(.001f));
            rig.Stop();
            rig.Begin();
            Assert.That(body.angularVelocity.sqrMagnitude, Is.LessThan(1e-6f));
#if UNITY_6000_0_OR_NEWER
            Assert.That(body.linearVelocity.sqrMagnitude, Is.LessThan(1e-6f));
#else
            Assert.That(body.velocity.sqrMagnitude, Is.LessThan(1e-6f));
#endif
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
