using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MeshTools.Dismemberment.Editor.Tests
{
    public sealed class SkinnedMeshCutSeamTests
    {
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
