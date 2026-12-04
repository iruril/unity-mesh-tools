using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MeshTools.Dismemberment.Editor.Tests
{
    public sealed class SkinnedMeshCutSeamTests
    {
        [Test]
        public void DetachedBranchesReuseRimSlotsAndPreserveMixedAndOppositeWeights()
        {
            var root = new GameObject("Rig");
            var mesh = new Mesh();
            try
            {
                Transform Bone(string name, Transform parent)
                {
                    var bone = new GameObject(name).transform;
                    bone.SetParent(parent, false);
                    return bone;
                }
                var arm = Bone("Arm", root.transform);
                var hand = Bone("Hand", arm);
                var other = Bone("Other", root.transform);
                var bones = new[] { arm, hand, other };
                mesh.vertices = new[] { Vector3.up, Vector3.right, Vector3.forward, Vector3.one };
                mesh.bindposes = Enumerable.Repeat(Matrix4x4.identity, 4).ToArray();
                BoneWeight Weight(int index) => new BoneWeight { boneIndex0 = index, weight0 = 1 };
                mesh.boneWeights = new[] { Weight(3), Weight(0), Weight(2),
                    new BoneWeight { boneIndex0 = 2, weight0 = .6f, boneIndex1 = 1, weight1 = .4f } };
                var skin = root.AddComponent<SkinnedMeshRenderer>();
                skin.sharedMesh = mesh;
                skin.bones = new[] { arm, hand, other, arm };
                var legacy = new[] { new SkinnedMeshCutSeams.Slot { group = 0, source = 0 } };
                var seams = root.AddComponent<SkinnedMeshCutSeams>();
                seams.Configure("Body", legacy);
                arm.localRotation = Quaternion.Euler(30, 15, 10);
                seams.SetCut(0, root.transform, true);
                var previous = seams.Capture();
                seams.ResetCuts();
                Object.DestroyImmediate(seams);
                var roots = new[] { new[] { arm } };
                var slots = SkinnedMeshCutSeamBuilder.IncludeDetachedBranches(mesh, legacy, bones, roots);
                Assert.That(slots.Length, Is.EqualTo(2));
                Assert.That(slots[1].source, Is.EqualTo(1));
                var weights = mesh.boneWeights;
                Assert.That(weights.Select(w => w.boneIndex0), Is.EqualTo(new[] { 3, 3, 2, 2 }));
                Assert.That(weights[3].boneIndex1, Is.EqualTo(4));
                Assert.That(weights[3].weight1, Is.EqualTo(.4f).Within(.0001f));
                Assert.That(SkinnedMeshCutSeamBuilder.IncludeDetachedBranches(mesh, slots, bones, roots), Is.SameAs(slots));
                skin.bones = new[] { arm, hand, other, arm, hand };
                seams = root.AddComponent<SkinnedMeshCutSeams>();
                seams.Configure("Body", slots);
                arm.localRotation = Quaternion.Euler(8, 70, 3);
                seams.SetCut(0, root.transform, true);
                var current = seams.Capture();
                seams.Restore(previous);
                var restored = seams.Capture();
                Assert.That(restored.bindposes[0], Is.EqualTo(previous.bindposes[0]));
                Assert.That(restored.bindposes[1], Is.EqualTo(current.bindposes[1]));
                Assert.That(skin.bones[2], Is.SameAs(other));
                seams.ResetCuts();
                Assert.That(skin.sharedMesh, Is.SameAs(mesh));
            }
            finally { Object.DestroyImmediate(root); Object.DestroyImmediate(mesh); }
        }

        [Test]
        public void CutPreservesOnlyItsRimAcrossMotionRestoreAndReuse()
        {
            var root = new GameObject("Rig");
            var mesh = new Mesh();
            var baked = new Mesh();
            try
            {
                var limb = new GameObject("Limb").transform;
                limb.SetParent(root.transform, false);
                var skin = root.AddComponent<SkinnedMeshRenderer>();
                mesh.vertices = new[] { Vector3.up, Vector3.right, Vector3.zero, Vector3.forward,
                    Vector3.up, Vector3.right, Vector3.zero };
                mesh.bindposes = new[] { Matrix4x4.identity };
                mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, 7).ToArray();
                mesh.subMeshCount = 2;
                mesh.SetTriangles(new[] { 0,1,3, 0,3,2 }, 0);
                mesh.SetTriangles(new[] { 4,5,6 }, 1);
                var slots = SkinnedMeshCutSeamBuilder.Prepare(mesh, new[] { -1, 2 });
                Assert.That(slots, Has.Length.EqualTo(1));
                skin.sharedMesh = mesh;
                skin.bones = new[] { limb, limb };
                skin.rootBone = root.transform;
                var seams = root.AddComponent<SkinnedMeshCutSeams>();
                seams.Configure("Torso", slots);
                limb.localRotation = Quaternion.Euler(20, 30, 50);
                skin.BakeMesh(baked);
                var atCut = baked.vertices;
                seams.SetCut(2, root.transform, true);
                var saved = seams.Capture();
                limb.localRotation = Quaternion.Euler(0, 120, 15);
                void Check()
                {
                    skin.BakeMesh(baked);
                    var after = baked.vertices;
                    foreach (int i in new[] { 0, 1, 2, 4, 5, 6 })
                        Assert.That(Vector3.Distance(after[i], atCut[i]), Is.LessThan(.00001f));
                    Assert.That(Vector3.Distance(after[3], atCut[3]), Is.GreaterThan(.1f));
                }
                Check();
                seams.ResetCuts();
                Assert.That(skin.sharedMesh, Is.SameAs(mesh));
                seams.SetCut(2, root.transform, true);
                seams.Restore(saved);
                Check();
                seams.SetCut(2, root.transform, false);
                Assert.That(skin.bones.All(b => b == limb), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(baked);
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
