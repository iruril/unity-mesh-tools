using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MeshTools.Dismemberment.Editor.Tests
{
    public sealed class SkinnedMeshCutModelTests
    {
        private Scene scene;
        private GameObject model;
        private Transform bone;
        private SkinnedMeshRenderer[] skins;
        private SkinnedMeshModelCutterWindow window;
        private readonly List<Object> owned = new List<Object>();
        private string folder;

        [SetUp]
        public void SetUp()
        {
            scene = EditorSceneManager.NewPreviewScene();
            model = new GameObject("Model");
            SceneManager.MoveGameObjectToScene(model, scene);
            bone = Child(model.transform, "Rig");
            bone = Child(bone, "Bone");
            var visuals = Child(model.transform, "Visuals");
            skins = new[] { CreateSkin(visuals, "Body", -.6f), CreateSkin(visuals, "Clothing", .6f) };
            window = ScriptableObject.CreateInstance<SkinnedMeshModelCutterWindow>();
            window.SetModel(model);
            folder = "Assets/ModelCutTest_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", folder.Substring(7));
            Set("m_outputFolder", folder);
            Set("m_outputName", "Cut");
            Set("m_createSceneObjects", false);
            Set("m_planePosition", Vector3.zero);
            Set("m_planeEuler", Vector3.zero);
            Set("m_planeSize", Vector2.one * 10);
            Set("m_generateCap", false);
        }

        [TearDown]
        public void TearDown()
        {
            if (window != null) Object.DestroyImmediate(window);
            EditorSceneManager.ClosePreviewScene(scene);
            foreach (var item in owned) if (item != null) Object.DestroyImmediate(item);
            owned.Clear();
            AssetDatabase.DeleteAsset(folder);
        }

        [Test]
        public void RemoveEmptyBodies_CleansOwnedAndIncomingJointsWithoutReparentingTriggers()
        {
            var empty = bone.gameObject.AddComponent<Rigidbody>();
            var trigger = Child(bone, "Trigger").gameObject.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            var survivor = Child(bone, "Arm").gameObject.AddComponent<Rigidbody>();
            Child(survivor.transform, "Compound").gameObject.AddComponent<BoxCollider>();
            var hand = Child(survivor.transform, "Hand").gameObject.AddComponent<Rigidbody>();
            hand.gameObject.AddComponent<BoxCollider>();
            var ownedJoint = bone.gameObject.AddComponent<FixedJoint>();
            ownedJoint.connectedBody = survivor;
            var incomingJoint = survivor.gameObject.AddComponent<FixedJoint>();
            incomingJoint.connectedBody = empty;
            var keptJoint = hand.gameObject.AddComponent<FixedJoint>();
            keptJoint.connectedBody = survivor;
            var unrelated = Child(model.transform, "UnrelatedEmpty").gameObject.AddComponent<Rigidbody>();
            int callbacks = 0;

            int removed = SkinnedMeshCutRagdoll.RemoveEmptyBodies(model, new[] { empty, survivor }, body =>
            {
                Assert.That(body, Is.EqualTo(empty));
                Assert.That(body != null, Is.True);
                callbacks++;
            });

            Assert.That(removed, Is.EqualTo(1));
            Assert.That(callbacks, Is.EqualTo(1));
            Assert.That(empty == null && trigger == null && ownedJoint == null && incomingJoint == null, Is.True);
            Assert.That(survivor != null && unrelated != null && keptJoint != null, Is.True);
            Assert.That(keptJoint.connectedBody, Is.EqualTo(survivor));
            Assert.That(survivor.transform.parent, Is.EqualTo(bone));
            Assert.That(hand.transform.parent, Is.EqualTo(survivor.transform));
        }

        [Test]
        public void RemoveEmptyBodies_RejectsBodiesOutsideOutputBeforeChangingAnything()
        {
            var body = bone.gameObject.AddComponent<Rigidbody>();
            var output = Child(model.transform, "Output").gameObject;
            Assert.Throws<ArgumentException>(() => SkinnedMeshCutRagdoll.RemoveEmptyBodies(output, new[] { body }));
            Assert.That(body != null, Is.True);
        }

        [Test]
        public void DefaultSelection_ExportsSeparateMeshesAndOriginalHierarchy()
        {
            var assets = window.GenerateAssets();
            var part = assets.OfType<GameObject>().Single(value => value.name == "Cut_PART");
            var remainder = assets.OfType<GameObject>().Single(value => value.name == "Cut_REMAIN");
            foreach (var root in new[] { part, remainder })
            {
                Assert.That(root.GetComponent<SkinnedMeshCutBoneMap>(), Is.Null);
                Assert.That(root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length, Is.EqualTo(2));
                foreach (var source in skins)
                {
                    var output = root.transform.Find("Model/Visuals/" + source.name).GetComponent<SkinnedMeshRenderer>();
                    Assert.That(output.bones.Single(), Is.EqualTo(root.transform.Find("Model/Rig/Bone")));
                    Assert.That(output.sharedMesh, Is.Not.SameAs(source.sharedMesh));
                    Assert.That(output.sharedMaterials, Is.EqualTo(source.sharedMaterials));
                }
            }
            Assert.That(skins.All(skin => skin.enabled), Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AccessoryTipsFollowOnlyTheSelectedSkin(bool includeAccessory)
        {
            Transform accessory = Child(bone, "Accessory");
            Transform tip = Child(accessory, "Tip");
            tip.localPosition = new Vector3(0.1f, 0.2f, -0.3f);
            tip.gameObject.SetActive(false);
            tip.gameObject.AddComponent<BoxCollider>();
            Child(bone, "Unrelated");
            skins[1].bones = new[] { accessory };
            skins[1].rootBone = accessory;
            skins[1].sharedMesh.bindposes = new[] { accessory.worldToLocalMatrix * skins[1].transform.localToWorldMatrix };
            if (!includeAccessory)
            {
                Settings.AllRenderers = false;
                Settings.RendererPaths = new[] { SkinnedMeshCutModelUtility.RendererKey(model, skins[0]) };
            }

            foreach (var output in window.GenerateAssets().OfType<GameObject>())
            {
                var exported = output.transform.Find("Model/Rig/Bone/Accessory");
                Assert.That(exported != null, Is.EqualTo(includeAccessory));
                Assert.That(output.transform.Find("Model/Rig/Bone/Unrelated"), Is.Null);
                if (!includeAccessory) continue;
                var exportedTip = exported.Find("Tip");
                Assert.That(exportedTip, Is.Not.Null);
                Assert.That(exportedTip.localPosition, Is.EqualTo(tip.localPosition));
                Assert.That(exportedTip.gameObject.activeSelf, Is.False);
                Assert.That(exportedTip.GetComponent<Collider>(), Is.Null);
            }
        }

        [Test]
        public void SubsetSelection_ExportsOnlySelectedRenderer()
        {
            Settings.AllRenderers = false;
            Settings.RendererPaths = new[] { "Visuals/Clothing|0" };
            var prefab = window.GeneratePartAssets().OfType<GameObject>().Single();
            Assert.That(prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single().name, Is.EqualTo("Clothing"));
        }

        [Test]
        public void PerRendererMasks_RoundTripAndControlEachOutputIndependently()
        {
            Settings.Masks = new[] { Mask(skins[0], SkinnedMeshCutMaskMode.KeepPart), Mask(skins[1], SkinnedMeshCutMaskMode.KeepRemainder) };
            var preset = window.CapturePreset();
            owned.Add(preset);
            AssetDatabase.CreateAsset(preset, folder + "/Preset.asset");
            AssetDatabase.SaveAssets();
            Settings.Masks[0].Triangles[0] = SkinnedMeshCutMaskMode.Auto;
            window.ApplyPreset(AssetDatabase.LoadAssetAtPath<SkinnedMeshCutPreset>(folder + "/Preset.asset"));
            Assert.That(Settings.Masks[0].Triangles.All(mode => mode == SkinnedMeshCutMaskMode.KeepPart), Is.True);
            var assets = window.GenerateAssets();
            Assert.That(assets.OfType<GameObject>().Single(value => value.name == "Cut_PART")
                .GetComponentsInChildren<SkinnedMeshRenderer>(true).Single().name, Is.EqualTo("Body"));
            Assert.That(assets.OfType<GameObject>().Single(value => value.name == "Cut_REMAIN")
                .GetComponentsInChildren<SkinnedMeshRenderer>(true).Single().name, Is.EqualTo("Clothing"));
            owned.Remove(preset);
        }

        [Test]
        public void ColliderExclusion_IsPerComponentAndOnlyAffectsPart()
        {
            bone.gameObject.AddComponent<Rigidbody>();
            bone.gameObject.AddComponent<BoxCollider>();
            bone.gameObject.AddComponent<BoxCollider>();
            Set("m_ragdollMode", SkinnedMeshCutRagdollMode.Existing);
            Settings.ExcludedColliders = new[] { "Rig/Bone||0" };
            var assets = window.GenerateAssets();
            Assert.That(assets.OfType<GameObject>().Single(value => value.name == "Cut_PART")
                .GetComponentsInChildren<Collider>(true).Length, Is.EqualTo(1));
            Assert.That(assets.OfType<GameObject>().Single(value => value.name == "Cut_REMAIN")
                .GetComponentsInChildren<Collider>(true).Length, Is.EqualTo(2));
        }

        [Test]
        public void AllCollidersExcluded_CanStillGeneratePart()
        {
            bone.gameObject.AddComponent<Rigidbody>();
            bone.gameObject.AddComponent<BoxCollider>();
            bone.gameObject.AddComponent<BoxCollider>();
            Set("m_ragdollMode", SkinnedMeshCutRagdollMode.Existing);
            Settings.ExcludedColliders = new[] { "Rig/Bone||0", "Rig/Bone||1" };
            var prefab = window.GeneratePartAssets().OfType<GameObject>().Single();
            Assert.That(prefab.GetComponentsInChildren<Collider>(true), Is.Empty);
            Assert.That(prefab.GetComponentsInChildren<Rigidbody>(true), Is.Empty);
            Assert.That(prefab.GetComponentsInChildren<Joint>(true), Is.Empty);
        }

        [Test]
        public void ExcludedPhysicsBone_RemovesItsBodyAndIncomingJointsButKeepsValidConnections()
        {
            Rigidbody excluded = bone.gameObject.AddComponent<Rigidbody>();
            bone.gameObject.AddComponent<BoxCollider>();
            bone.gameObject.AddComponent<SphereCollider>().isTrigger = true;
            Transform secondBone = Child(bone.parent, "SecondBone");
            Rigidbody second = secondBone.gameObject.AddComponent<Rigidbody>();
            secondBone.gameObject.AddComponent<BoxCollider>();
            secondBone.gameObject.AddComponent<FixedJoint>().connectedBody = excluded;
            skins[1].bones = new[] { secondBone };
            skins[1].rootBone = secondBone;
            skins[1].sharedMesh.bindposes = new[] { secondBone.worldToLocalMatrix * skins[1].transform.localToWorldMatrix };
            Transform thirdBone = Child(bone.parent, "ThirdBone");
            thirdBone.gameObject.AddComponent<Rigidbody>();
            thirdBone.gameObject.AddComponent<BoxCollider>();
            thirdBone.gameObject.AddComponent<FixedJoint>().connectedBody = second;
            var thirdSkin = CreateSkin(skins[1].transform.parent, "ThirdSkin", 1.2f);
            thirdSkin.bones = new[] { thirdBone };
            thirdSkin.rootBone = thirdBone;
            thirdSkin.sharedMesh.bindposes = new[] { thirdBone.worldToLocalMatrix * thirdSkin.transform.localToWorldMatrix };
            Set("m_ragdollMode", SkinnedMeshCutRagdollMode.Existing);
            Settings.ExcludedColliders = new[] { "Rig/Bone||0" };
            var prefab = window.GeneratePartAssets().OfType<GameObject>().Single();
            Assert.That(prefab.transform.Find("Model/Rig/Bone").GetComponent<Rigidbody>(), Is.Null);
            Assert.That(prefab.GetComponentsInChildren<Rigidbody>(true).Length, Is.EqualTo(2));
            Assert.That(prefab.transform.Find("Model/Rig/SecondBone").GetComponents<Joint>(), Is.Empty);
            var joint = prefab.GetComponentsInChildren<Joint>(true).Single();
            Assert.That(joint.connectedBody, Is.EqualTo(prefab.transform.Find("Model/Rig/SecondBone").GetComponent<Rigidbody>()));
            Assert.That(excluded, Is.Not.Null);
            Assert.That(second.GetComponent<FixedJoint>().connectedBody, Is.SameAs(excluded));
        }

        [Test]
        public void InvalidSecondaryMask_FailsBeforeCreatingAssets()
        {
            var mask = Mask(skins[1], SkinnedMeshCutMaskMode.KeepPart);
            mask.TopologyHash++;
            Settings.Masks = new[] { mask };
            Assert.Throws<InvalidOperationException>(() => window.GenerateAssets());
            Assert.That(AssetDatabase.FindAssets("", new[] { folder }), Is.Empty);
        }

        [Test]
        public void SecondaryRendererPhysics_IsIncludedWithoutReferenceWeights()
        {
            Transform secondBone = Child(bone.parent, "SecondBone");
            bone.gameObject.AddComponent<Rigidbody>();
            bone.gameObject.AddComponent<BoxCollider>();
            secondBone.gameObject.AddComponent<Rigidbody>();
            secondBone.gameObject.AddComponent<BoxCollider>();
            skins[1].bones = new[] { secondBone };
            skins[1].rootBone = secondBone;
            skins[1].sharedMesh.bindposes = new[] { secondBone.worldToLocalMatrix * skins[1].transform.localToWorldMatrix };
            Set("m_ragdollMode", SkinnedMeshCutRagdollMode.Existing);
            var prefab = window.GeneratePartAssets().OfType<GameObject>().Single();
            Assert.That(prefab.GetComponentsInChildren<Rigidbody>(true).Length, Is.EqualTo(2));
        }

        [Test]
        public void EmptySelection_FailsWithoutWritingAssets()
        {
            Settings.AllRenderers = false;
            Assert.Throws<InvalidOperationException>(() => window.GenerateAssets());
            Assert.That(AssetDatabase.FindAssets("", new[] { folder }), Is.Empty);
        }

        [TestCase(typeof(BoxCollider))]
        [TestCase(typeof(SphereCollider))]
        [TestCase(typeof(CapsuleCollider))]
        public void ColliderPicking_HitsInteriorAndRejectsOutside(Type shape)
        {
            var collider = (Collider)bone.gameObject.AddComponent(shape);
            var gizmo = new SkinnedMeshCutColliderGizmo(collider);
            Assert.That(gizmo.Raycast(Matrix4x4.identity, new Ray(new Vector3(0, 0, -5), Vector3.forward),
                out float distance), Is.True);
            Assert.That(distance, Is.GreaterThan(0));
            Assert.That(gizmo.Raycast(Matrix4x4.identity, new Ray(new Vector3(5, 0, -5), Vector3.forward),
                out _), Is.False);
        }

        [Test]
        public void ModelTransform_PreservesRelativeRendererAndBoneTransforms()
        {
            model.transform.SetPositionAndRotation(new Vector3(3, 2, 4), Quaternion.Euler(0, 35, 0));
            model.transform.localScale = new Vector3(2, 1, 3);
            foreach (var skin in skins)
                skin.sharedMesh.bindposes = new[] { bone.worldToLocalMatrix * skin.transform.localToWorldMatrix };
            var prefab = window.GeneratePartAssets().OfType<GameObject>().Single();
            var outputs = prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < skins.Length; i++)
            {
                var expected = bone.worldToLocalMatrix * skins[i].transform.localToWorldMatrix;
                var actual = outputs[i].bones[0].worldToLocalMatrix * outputs[i].transform.localToWorldMatrix;
                for (int element = 0; element < 16; element++)
                    Assert.That(actual[element], Is.EqualTo(expected[element]).Within(.0001f));
            }
        }

        [Test]
        public void OldSingleRendererPreset_LoadsWithAllRenderersSelected()
        {
            var preset = window.CapturePreset();
            owned.Add(preset);
            preset.ModelSettings = null;
            Settings.AllRenderers = false;
            Settings.RendererPaths = Array.Empty<string>();
            window.ApplyPreset(preset);
            Assert.That(Settings.AllRenderers, Is.True);
            Assert.That(window.GeneratePartAssets().OfType<GameObject>().Single()
                .GetComponentsInChildren<SkinnedMeshRenderer>(true).Length, Is.EqualTo(2));
        }

        [Test]
        public void SharedSelection_PreservesLegacyAndComponentKeysAndRejectsMissingPaths()
        {
            skins[1].gameObject.SetActive(false);
            var sources = SkinnedMeshCutModelUtility.GetRenderers(model);
            Assert.That(sources, Is.EqualTo(skins));
            Assert.That(SkinnedMeshCutModelUtility.FindReferenceRenderer(model, skins[1].sharedMesh), Is.SameAs(skins[1]));
            var missing = new Mesh();
            owned.Add(missing);
            Assert.That(SkinnedMeshCutModelUtility.FindReferenceRenderer(model, missing), Is.Null);
            Func<SkinnedMeshRenderer, string> legacy = skin => AnimationUtility.CalculateTransformPath(skin.transform, model.transform);
            Assert.That(SkinnedMeshCutModelUtility.SelectRenderers(sources, false, new[] { "Visuals/Clothing" }, legacy),
                Is.EqualTo(new[] { skins[1] }));
            Assert.That(SkinnedMeshCutModelUtility.SelectRenderers(sources, false, new[] { "Visuals/Clothing|0" },
                skin => SkinnedMeshCutModelUtility.RendererKey(model, skin)), Is.EqualTo(new[] { skins[1] }));
            Assert.Throws<InvalidOperationException>(() => SkinnedMeshCutModelUtility.SelectRenderers(sources, false,
                new[] { "Missing" }, legacy));
            Assert.Throws<InvalidOperationException>(() => SkinnedMeshCutModelUtility.SelectRenderers(sources, false,
                Array.Empty<string>(), legacy));
        }

        [Test]
        public void SharedMaskValidation_RejectsChangedMeshAndTopologyWithoutChangingStoredMask()
        {
            var mask = Mask(skins[0], SkinnedMeshCutMaskMode.KeepPart);
            Assert.That(SkinnedMeshCutModelUtility.ValidateMask(skins[0], mask.SourceMesh, mask.TopologyHash, mask.Triangles),
                Is.SameAs(mask.Triangles));
            Assert.Throws<InvalidOperationException>(() => SkinnedMeshCutModelUtility.ValidateMask(skins[0],
                skins[1].sharedMesh, mask.TopologyHash, mask.Triangles));
            Assert.Throws<InvalidOperationException>(() => SkinnedMeshCutModelUtility.ValidateMask(skins[0],
                mask.SourceMesh, mask.TopologyHash + 1, mask.Triangles));
            Assert.That(mask.Triangles.All(mode => mode == SkinnedMeshCutMaskMode.KeepPart), Is.True);
        }

        [Test]
        public void SharedPreview_RestoresAuthorMeshAndDisposesOnlyOwnedResources()
        {
            var original = skins[0].sharedMesh;
            var cut = Object.Instantiate(original);
            owned.Add(cut);
            var borrowedMask = Object.Instantiate(original);
            owned.Add(borrowedMask);
            var preview = new SkinnedMeshCutModelPreview();
            try
            {
                skins[0].enabled = false;
                Vector3 separation = new Vector3(1, 2, 3);
                preview.Add(skins[0], skins[0], cut, skins[0].sharedMaterials, separation, "PART");
                preview.AddMask(skins[1], skins[1], borrowedMask, skins[1].sharedMaterials);
                var display = skins[0].transform.Find("Body PART");
                var baked = display.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(skins[0].sharedMesh, Is.SameAs(original));
                Assert.That(baked, Is.Not.SameAs(cut));
                Assert.That(baked.vertexCount, Is.EqualTo(cut.vertexCount));
                Assert.That(display.GetComponent<MeshRenderer>().enabled, Is.False);
                Assert.That(Vector3.Distance(display.position - skins[0].transform.position, separation), Is.LessThan(.00001f));
                preview.Clear();
                Assert.That(display == null && baked == null, Is.True);
                Assert.That(cut != null && borrowedMask != null && original != null, Is.True);
                Assert.That(skins[1].transform.Find("Clothing MASK") == null, Is.True);
            }
            finally { preview.Dispose(); }
        }

        [Test]
        public void SharedAuthoringRenderer_ReusesCloneAndMapsBonesWithoutChangingSource()
        {
            var previous = StageUtility.GetCurrentStage();
            var stage = ScriptableObject.CreateInstance<SkinnedMeshCutPreviewStage>();
            stage.Initialize(skins[0]);
            try
            {
                StageUtility.GoToStage(stage, true);
                int materialRequests = 0;
                var author = stage.IncludeRenderer(skins[1], source => { materialRequests++; return source.sharedMaterials; });
                Assert.That(stage.IncludeRenderer(skins[1], source => { materialRequests++; return source.sharedMaterials; }), Is.SameAs(author));
                Assert.That(materialRequests, Is.EqualTo(1));
                Assert.That(stage.IncludeRenderer(skins[0]), Is.SameAs(stage.Renderer));
                Assert.That(author.bones[0], Is.SameAs(stage.Map(bone)));
                Assert.That(author.rootBone, Is.SameAs(stage.Map(skins[1].rootBone)));
                Assert.That(author.sharedMesh, Is.SameAs(skins[1].sharedMesh));
                Assert.That(skins[1].bones[0], Is.SameAs(bone));
                Assert.That(author.gameObject.scene, Is.Not.EqualTo(scene));
            }
            finally
            {
                StageUtility.GoToStage(previous, false);
                if (stage != null) Object.DestroyImmediate(stage);
            }
        }

        private SkinnedMeshCutModelSettings Settings => (SkinnedMeshCutModelSettings)Field("m_modelSettings").GetValue(window);

        [TestCase(false, false, new[] { "Body MODEL" })]
        [TestCase(true, false, new[] { "Body PART", "Body REMAIN" })]
        [TestCase(false, true, new[] { "Body MASK" })]
        public void SelectedDisabledSourceIsVisibleOnlyInTheEditingStage(bool showResult, bool paintMask, string[] expected)
        {
            skins[0].enabled = false;
            Settings.AllRenderers = false;
            Settings.RendererPaths = new[] { SkinnedMeshCutModelUtility.RendererKey(model, skins[0]) };
            Set("m_showResult", showResult);
            Set("m_maskBrushEnabled", paintMask);
            Set("m_maskRendererPath", Settings.RendererPaths[0]);

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(SkinnedMeshModelCutterWindow);
            type.GetMethod("OpenPosePreview", flags).Invoke(window, null);
            if (paintMask)
            {
                var editor = (SkinnedMeshCutMaskEditor)type.GetMethod("MaskEditor", flags).Invoke(window, new object[] { skins[0] });
                Field("m_maskBrushEnabled").SetValue(editor, true);
            }
            type.GetMethod("RefreshCutPreview", flags).Invoke(window, null);

            var stage = (SkinnedMeshCutPreviewStage)Field("m_previewStage").GetValue(window);
            var visible = stage.scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Renderer>())
                .Where(renderer => renderer.enabled).Select(renderer => renderer.name).ToArray();
            Assert.That(Field("m_previewError").GetValue(window), Is.Null);
            Assert.That(visible, Is.EquivalentTo(expected));
            Assert.That(skins[0].enabled, Is.False);
            Assert.That(skins[1].enabled, Is.True);
            type.GetMethod("ClosePosePreview", flags).Invoke(window, null);
            Assert.That(skins[0].enabled, Is.False);
        }

        [Test]
        public void PreviewSelection_HidesUncheckedReferenceAndRestoresSharedCollider()
        {
            var privateBone = Child(bone, "Private");
            skins[0].bones = new[] { privateBone };
            skins[0].rootBone = privateBone;
            bone.gameObject.AddComponent<Rigidbody>();
            bone.gameObject.AddComponent<BoxCollider>();
            privateBone.gameObject.AddComponent<Rigidbody>();
            privateBone.gameObject.AddComponent<BoxCollider>();
            Set("m_ragdollMode", SkinnedMeshCutRagdollMode.Existing);
            Settings.AllRenderers = false;
            Settings.RendererPaths = new[] { SkinnedMeshCutModelUtility.RendererKey(model, skins[1]) };
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            void Call(string name) => typeof(SkinnedMeshModelCutterWindow).GetMethod(name, flags).Invoke(window, null);
            void Refresh()
            {
                Call("StartColliderSelection");
                Call("RefreshCutPreview");
            }
            int Targets() => ((System.Collections.ICollection)Field("m_colliderTargets").GetValue(window)).Count;
            string[] Display()
            {
                var stage = (SkinnedMeshCutPreviewStage)Field("m_previewStage").GetValue(window);
                return stage.scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Renderer>(true))
                    .Where(renderer => renderer.enabled).Select(renderer => renderer.name).ToArray();
            }
            Refresh();
            Assert.That(Display(), Is.EquivalentTo(new[] { "Clothing MODEL" }));
            Assert.That(Targets(), Is.EqualTo(1));
            Settings.ExcludedColliders = new[] { "Rig/Bone/Private||0" };
            var bulk = typeof(SkinnedMeshModelCutterWindow).GetMethod("SetVisibleCollidersExcluded", flags);
            bulk.Invoke(window, new object[] { true });
            Assert.That(Settings.ExcludedColliders, Does.Contain("Rig/Bone||0"));
            bulk.Invoke(window, new object[] { false });
            Assert.That(Settings.ExcludedColliders, Is.EquivalentTo(new[] { "Rig/Bone/Private||0" }));
            Settings.RendererPaths = Array.Empty<string>();
            Refresh();
            Assert.That(Display(), Is.Empty);
            Assert.That(Targets(), Is.Zero);
            Settings.AllRenderers = true;
            Refresh();
            Assert.That(Display(), Is.EquivalentTo(new[] { "Body MODEL", "Clothing MODEL" }));
            Assert.That(Targets(), Is.EqualTo(2));
        }

        [TestCase(0f)]
        [TestCase(90f)]
        [TestCase(37f)]
        public void BothCutSidesBindAndDetachFromTheSameMovingBone(float angle)
        {
            Settings.ExportBoneMap = true;
            Set("m_planeEuler", new Vector3(angle, 0, 0));
            Set("m_generateCap", true);
            var tip = Child(bone, "Tip");
            var prefabs = window.GenerateAssets().OfType<GameObject>().ToArray();
            Assert.That(prefabs.Length, Is.EqualTo(2));
            model.transform.SetPositionAndRotation(new Vector3(3, -2, 7), Quaternion.Euler(13, 29, -8));
            model.transform.localScale = Vector3.one * 1.5f;
            var pieces = prefabs.Select(prefab =>
            {
                var instance = Object.Instantiate(prefab);
                SceneManager.MoveGameObjectToScene(instance, scene);
                return instance.GetComponent<SkinnedMeshCutBoneMap>();
            }).ToArray();

            foreach (var piece in pieces)
            {
                var output = piece.GetComponentsInChildren<SkinnedMeshRenderer>().First();
                Assert.That(output.sharedMesh.subMeshCount, Is.GreaterThan(1));
                piece.BindToSource(model.transform);
                Assert.That(output.bones[0] == bone, Is.True);
                Assert.That(output.rootBone == bone, Is.True);
            }
            bone.localRotation = Quaternion.Euler(11, 42, 22);
            tip.localPosition = Vector3.up;
            foreach (var piece in pieces)
            {
                var output = piece.GetComponentsInChildren<SkinnedMeshRenderer>().First();
                var baked = new Mesh();
                owned.Add(baked);
                output.BakeMesh(baked);
                Vector3 before = output.transform.TransformPoint(baked.vertices[0]);
                piece.CopyPoseFrom(model.transform);
                output.BakeMesh(baked);
                Assert.That(Vector3.Distance(before, output.transform.TransformPoint(baked.vertices[0])), Is.LessThan(.001f));
                Assert.That(output.bones[0] == bone, Is.False);
                Assert.That(output.bones[0].IsChildOf(piece.transform), Is.True);
                Assert.That(Vector3.Distance(output.bones[0].Find("Tip").position, tip.position), Is.LessThan(.001f));
            }
            var a = pieces[0].GetComponentInChildren<SkinnedMeshRenderer>().bones[0];
            var b = pieces[1].GetComponentInChildren<SkinnedMeshRenderer>().bones[0];
            var stopped = b.position;
            a.position += Vector3.up;
            bone.position += Vector3.right;
            Assert.That(b.position, Is.EqualTo(stopped));
        }

        /// <summary>프리팹으로 준비한 두 원본을 같은 출력에 번갈아 복사하고 독립 연결과 자세를 검증합니다.</summary>
        [Test]
        public void PreparedPoseCanSwitchOwnersAndDetachAfterBinding()
        {
            Settings.ExportBoneMap = true;
            var prefab = window.GeneratePartAssets().OfType<GameObject>().Single();
            var template = prefab.GetComponent<SkinnedMeshCutBoneMap>();
            var first = template.ResolvePoseSource(model.transform);
            var other = Object.Instantiate(model);
            SceneManager.MoveGameObjectToScene(other, scene);
            var second = template.ResolvePoseSource(other.transform);
            var nextBone = other.transform.Find("Rig/Bone");
            var instance = Object.Instantiate(prefab);
            SceneManager.MoveGameObjectToScene(instance, scene);
            var map = instance.GetComponent<SkinnedMeshCutBoneMap>();
            var skin = instance.GetComponentInChildren<SkinnedMeshRenderer>();
            map.CopyPreparedPose(first);
            var independent = skin.bones[0];
            bone.localPosition += Vector3.right;
            map.CopyPreparedPose(first);
            Assert.That(Vector3.Distance(independent.position, bone.position), Is.LessThan(.0001f));

            other.transform.SetPositionAndRotation(Vector3.up * 4, Quaternion.Euler(0, 38, 0));
            nextBone.localRotation = Quaternion.Euler(12, 37, -14);
            nextBone.localScale = Vector3.one * .8f;
            map.CopyPreparedPose(second);
            Assert.That(Vector3.Distance(independent.position, nextBone.position), Is.LessThan(.0001f));
            Assert.That(Quaternion.Angle(independent.rotation, nextBone.rotation), Is.LessThan(.1f));
            Assert.That(independent.localScale, Is.EqualTo(nextBone.localScale));
            map.BindToSource(model.transform);
            Assert.That(skin.bones[0], Is.EqualTo(bone));
            map.CopyPreparedPose(second);
            Assert.That(skin.bones[0], Is.EqualTo(independent));
            Assert.That(skin.rootBone.IsChildOf(instance.transform), Is.True);
        }

        /// <summary>원본이 바뀌어 대응할 수 없을 때 피벗이나 기존 출력의 일부를 덮어쓰지 않습니다.</summary>
        [Test]
        public void InvalidPreparedSourceIsRejectedBeforeCopying()
        {
            Settings.ExportBoneMap = true;
            var tip = Child(bone, "Tip");
            var prefab = window.GeneratePartAssets().OfType<GameObject>().Single();
            var instance = Object.Instantiate(prefab);
            SceneManager.MoveGameObjectToScene(instance, scene);
            var map = instance.GetComponent<SkinnedMeshCutBoneMap>();
            var source = map.ResolvePoseSource(model.transform);
            instance.transform.position = Vector3.up;
            tip.SetParent(model.transform);
            Assert.Throws<InvalidOperationException>(() => map.CopyPreparedPose(source));
            Assert.That(instance.transform.position, Is.EqualTo(Vector3.up));
            Assert.Throws<ArgumentNullException>(() => map.CopyPreparedPose(null));
        }

        [Test]
        public void WorldHandleScopeProjectsBonesInWorldSpaceAndRestoresTheCaller()
        {
            var point = new Vector3(1f, 2f, 3f);
            var incoming = Matrix4x4.Translate(new Vector3(2f, 3f, 4f));
            using (new Handles.DrawingScope(Color.yellow, incoming))
            {
                using (WorldHandleProbe.Open())
                {
                    Assert.That(Handles.matrix.MultiplyPoint3x4(point), Is.EqualTo(point));
                    Assert.That(Handles.color, Is.EqualTo(Color.white));
                }
                Assert.That(Handles.matrix, Is.EqualTo(incoming));
                Assert.That(Handles.color, Is.EqualTo(Color.yellow));
            }
        }

        private sealed class WorldHandleProbe : SkinnedMeshCutterWindowBase
        {
            internal static Handles.DrawingScope Open() => WorldHandleScope();
        }

        [Test]
        public void SceneChildBranchEditsPreserveParentOtherBranchesAndOtherSide()
        {
            var accessory = Child(bone, "Accessory");
            var tip = Child(accessory, "Tip");
            var outside = Child(bone.parent, "Outside");
            foreach (var skin in skins) skin.rootBone = bone.parent;
            Settings.ExportBoneMap = true;
            Settings.ExcludedPartBoneBranches = new[] { "Rig/Outside", "Rig/Bone/Accessory/Tip" };
            var plan = window.PreviewBonePlan(true);
            var stripped = plan.EditChildBranches(bone, false);
            Assert.That(stripped, Is.EquivalentTo(new[] { accessory, outside }));
            WriteExclusions(stripped);
            plan = window.PreviewBonePlan(true);
            Assert.That(plan.Entries.ContainsKey(bone), Is.True);
            Assert.That(plan.Entries.ContainsKey(accessory), Is.False);
            Assert.That(plan.Entries.ContainsKey(tip), Is.False);
            Assert.Throws<InvalidOperationException>(() => plan.EditChildBranches(accessory, true));
            WriteExclusions(plan.EditChildBranches(bone, true));
            Assert.That(window.PreviewBonePlan(true).Entries.ContainsKey(tip), Is.True);
            Assert.That(window.PreviewBonePlan(true).Entries.ContainsKey(outside), Is.False);
            Assert.That(window.PreviewBonePlan(false).Entries.ContainsKey(outside), Is.True);

            void WriteExclusions(Transform[] roots) => typeof(SkinnedMeshModelCutterWindow)
                .GetMethod("StoreSceneBoneExclusions", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(window, new object[] { roots });
        }

        [Test]
        public void ConsecutiveLeftClicksOnPreviewPointUpdateThePresetImmediately()
        {
            Child(bone, "Tip");
            Settings.ExportBoneMap = true;
            var type = typeof(SkinnedMeshCutterWindowBase);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var previousTool = Tools.current;
            var previousControl = HandleUtility.nearestControl;
            try
            {
                type.GetMethod("OpenPosePreview", flags).Invoke(window, null);
                type.GetMethod("RefreshSceneBones", flags).Invoke(window, null);
                var stage = (SkinnedMeshCutPreviewStage)Field("m_previewStage").GetValue(window);
                var point = stage.Map(bone);
                Assert.That(point, Is.Not.Null);
                const int control = 16519;
                Tools.current = Tool.Move;
                HandleUtility.nearestControl = control;
                var click = type.GetMethod("HandleBoneClick", flags);
                bool Click(int button, bool alt)
                {
                    var ev = new Event { type = EventType.MouseDown, button = button, alt = alt };
                    return (bool)click.Invoke(window, new object[] { EventType.MouseDown, ev, control, point });
                }
                Assert.That(Click(1, false), Is.False);
                Assert.That(Click(0, true), Is.False);
                Assert.That(Settings.BoneExclusions(true), Is.Empty);
                Assert.That(Click(0, false), Is.True);
                Assert.That(Settings.BoneExclusions(true), Is.EquivalentTo(new[] { "Rig/Bone" }));
                Assert.That(Click(0, false), Is.True);
                Assert.That(Settings.BoneExclusions(true), Is.Empty);
                Assert.That(Settings.BoneExclusions(false), Is.Empty);
            }
            finally
            {
                Tools.current = previousTool;
                HandleUtility.nearestControl = previousControl;
            }
        }

        [Test]
        public void ClickingTheSameBoneTogglesChildrenWithoutChangingOtherBranches()
        {
            var first = Child(bone, "First");
            var tip = Child(first, "Tip");
            var second = Child(bone, "Second");
            var outside = Child(bone.parent, "Outside");
            foreach (var skin in skins) skin.rootBone = bone.parent;
            Settings.ExportBoneMap = true;
            Settings.ExcludedPartBoneBranches = new[] { "Rig/Outside", "Rig/Bone/First" };
            var plan = window.PreviewBonePlan(true);
            Assert.That(plan.GetBranchToggle(second), Is.EqualTo(SkinnedMeshCutBonePlan.BranchToggle.None));
            Click(bone, SkinnedMeshCutBonePlan.BranchToggle.Exclude);
            Assert.That(plan.ExcludedBranches, Is.EquivalentTo(new[] { first, second, outside }));
            Assert.That(plan.GetBranchToggle(tip), Is.EqualTo(SkinnedMeshCutBonePlan.BranchToggle.None));
            Assert.That(plan.Entries[bone], Is.EqualTo(SkinnedMeshCutBonePlan.Reason.SkinWeight));
            Click(bone, SkinnedMeshCutBonePlan.BranchToggle.Include);
            Assert.That(plan.ExcludedBranches, Is.EquivalentTo(new[] { outside }));
            Assert.That(plan.Entries.ContainsKey(tip), Is.True);
            Click(bone, SkinnedMeshCutBonePlan.BranchToggle.Exclude);
            Click(first, SkinnedMeshCutBonePlan.BranchToggle.Include);
            Assert.That(plan.ExcludedBranches, Is.EquivalentTo(new[] { second, outside }));
            Assert.That(window.PreviewBonePlan(false).Entries.ContainsKey(second), Is.True);

            void Click(Transform target, SkinnedMeshCutBonePlan.BranchToggle expected)
            {
                Assert.That(plan.GetBranchToggle(target), Is.EqualTo(expected));
                typeof(SkinnedMeshModelCutterWindow)
                    .GetMethod("StoreSceneBoneExclusions", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(window, new object[] { plan.ToggleBranch(target) });
                plan = window.PreviewBonePlan(true);
            }
        }

        [Test]
        public void BranchPreviewAndOutputExcludeTheSelectedBoneAndAllDescendants()
        {
            Settings.ExportBoneMap = true;
            var branch = Child(bone, "Accessory");
            var leaf = Child(branch, "Tip");
            var sibling = Child(bone, "Sibling");
            var plan = window.PreviewBonePlan(true);
            var points = plan.GetBranchInclusion();
            Assert.That(points[branch] && points[leaf] && points[sibling], Is.True);
            Assert.That(points.ContainsKey(model.transform), Is.False);
            Settings.ExcludedPartBoneBranches = plan.SetBranchIncluded(branch, false)
                .Select(t => AnimationUtility.CalculateTransformPath(t, model.transform)).ToArray();
            Assert.That(Settings.ExcludedPartBoneBranches, Is.EqualTo(new[] { "Rig/Bone/Accessory" }));
            plan = window.PreviewBonePlan(true);
            points = plan.GetBranchInclusion();
            Assert.That(points[branch] || points[leaf], Is.False);
            Assert.That(points[sibling], Is.True);
            Assert.That(plan.Entries.ContainsKey(branch) || plan.Entries.ContainsKey(leaf), Is.False);
            var prefab = window.GeneratePartAssets().OfType<GameObject>().Single();
            Assert.That(prefab.GetComponentsInChildren<Transform>(true).Any(t => t.name == "Accessory" || t.name == "Tip"), Is.False);
            Assert.That(prefab.GetComponentsInChildren<Transform>(true).Any(t => t.name == "Sibling"), Is.True);
            Assert.That(window.PreviewBonePlan(false).GetBranchInclusion()[branch], Is.True);
            Assert.That(plan.SetBranchIncluded(branch, true), Is.Empty);
        }

        [Test]
        public void RestoringAnExcludedLeafKeepsSiblingSubtreesExcluded()
        {
            Settings.ExportBoneMap = true;
            var branch = Child(bone, "Accessory");
            var tip = Child(branch, "Tip");
            var otherTip = Child(branch, "OtherTip");
            var sibling = Child(bone, "Sibling");
            Settings.ExcludedPartBoneBranches = new[] { "Rig/Bone", "Rig/Bone/Accessory" };
            var plan = window.PreviewBonePlan(true);
            Assert.That(plan.GetBranchInclusion()[bone], Is.False);
            Assert.That(plan.Entries[bone], Is.EqualTo(SkinnedMeshCutBonePlan.Reason.SkinWeight));
            var restored = plan.SetBranchIncluded(tip, true);
            Assert.That(restored, Is.EquivalentTo(new[] { otherTip, sibling }));
            Settings.ExcludedPartBoneBranches = restored.Select(t => AnimationUtility.CalculateTransformPath(t, model.transform)).ToArray();
            plan = window.PreviewBonePlan(true);
            var points = plan.GetBranchInclusion();
            Assert.That(points[tip] && points[branch] && points[bone], Is.True);
            Assert.That(points[sibling] || points[otherTip], Is.False);
            Assert.That(plan.SetBranchIncluded(tip, false), Is.EquivalentTo(new[] { tip, sibling, otherTip }));
            Assert.Throws<ArgumentException>(() => plan.SetBranchIncluded(model.transform, false));
        }

        [Test]
        public void ExcludingWeightedBranchKeepsSkinAndAncestorsOnlyOnRequestedSide()
        {
            var tip = Child(bone, "Tip");
            Settings.ExportBoneMap = true;
            Settings.ExcludedPartBoneBranches = new[] { "Rig" };
            var preset = window.CapturePreset();
            owned.Add(preset);
            Settings.ExcludedPartBoneBranches[0] = "Other";
            window.ApplyPreset(preset);
            var partPlan = window.PreviewBonePlan(true);
            Assert.That(partPlan.Entries[bone], Is.EqualTo(SkinnedMeshCutBonePlan.Reason.SkinWeight));
            Assert.That(partPlan.Entries.ContainsKey(tip), Is.False);
            Assert.That(window.PreviewBonePlan(false).Entries.ContainsKey(tip), Is.True);
            foreach (var prefab in window.GenerateAssets().OfType<GameObject>())
            {
                var output = prefab.transform.Find("Model/Rig/Bone");
                Assert.That(output, Is.Not.Null);
                Assert.That(output.Find("Tip") != null, Is.EqualTo(prefab.name.EndsWith("_REMAIN")));
            }
            Assert.That(tip.parent, Is.EqualTo(bone));
        }

        [Test]
        public void BadSourceOrStalePresetFailsBeforeMutatingOutput()
        {
            Settings.ExportBoneMap = true;
            Settings.ExcludedRemainingBoneBranches = new[] { "Missing" };
            Assert.Throws<InvalidOperationException>(() => window.GenerateAssets());
            Assert.That(AssetDatabase.FindAssets("", new[] { folder }), Is.Empty);
            var prefab = window.GeneratePartAssets().OfType<GameObject>().Single();
            var instance = Object.Instantiate(prefab);
            SceneManager.MoveGameObjectToScene(instance, scene);
            var output = instance.GetComponentInChildren<SkinnedMeshRenderer>();
            var independentBone = output.bones[0];
            instance.transform.position = Vector3.up;
            var map = instance.GetComponent<SkinnedMeshCutBoneMap>();
            bone.name = "Renamed";
            Assert.Throws<InvalidOperationException>(() => map.BindToSource(model.transform));
            bone.name = "Bone";
            Child(bone.parent, "Bone");
            Assert.Throws<InvalidOperationException>(() => map.CopyPoseFrom(model.transform));
            Assert.That(output.bones[0] == independentBone, Is.True);
            Assert.That(instance.transform.position, Is.EqualTo(Vector3.up));
        }

        [Test]
        public void MaskedAccessoryIsOnlyMappedOnTheSideWithItsMesh()
        {
            Settings.ExportBoneMap = true;
            var accessory = Child(bone, "Accessory");
            Child(accessory, "Tip");
            skins[1].bones = new[] { accessory };
            skins[1].rootBone = accessory;
            skins[1].sharedMesh.bindposes = new[] { accessory.worldToLocalMatrix * skins[1].transform.localToWorldMatrix };
            Settings.Masks = new[] { Mask(skins[0], SkinnedMeshCutMaskMode.KeepPart),
                Mask(skins[1], SkinnedMeshCutMaskMode.KeepRemainder) };
            foreach (var prefab in window.GenerateAssets().OfType<GameObject>())
            {
                bool part = prefab.name.EndsWith("_PART");
                var plan = window.PreviewBonePlan(part);
                Assert.That(plan.Entries.ContainsKey(accessory), Is.EqualTo(!part));
                Assert.That(prefab.transform.Find("Model/Rig/Bone/Accessory/Tip") != null, Is.EqualTo(!part));
            }
        }

        private static FieldInfo Field(string name)
        {
            return typeof(SkinnedMeshModelCutterWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                ?? typeof(SkinnedMeshCutterWindowBase).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        }

        private void Set(string name, object value) => Field(name).SetValue(window, value);

        private SkinnedMeshCutModelSettings.RendererMask Mask(SkinnedMeshRenderer source, SkinnedMeshCutMaskMode mode)
        {
            return new SkinnedMeshCutModelSettings.RendererMask
            {
                Path = "Visuals/" + source.name + "|0", SourceMesh = source.sharedMesh,
                TopologyHash = SkinnedMeshCutBrushSurface.GetTopologyHash(source.sharedMesh),
                Triangles = Enumerable.Repeat(mode, source.sharedMesh.triangles.Length / 3).ToArray()
            };
        }

        private Transform Child(Transform parent, string name)
        {
            var child = new GameObject(name).transform;
            SceneManager.MoveGameObjectToScene(child.gameObject, scene);
            child.SetParent(parent, false);
            return child;
        }

        [Test]
        public void SequenceKeepsOriginalMaskIndicesAcrossTwoCuts()
        {
            var skin = skins[0];
            var settings = new SkinnedMeshCutEngine.Settings
            {
                Origin = skin.transform.TransformPoint(Vector3.forward * .22f),
                Rotation = skin.transform.rotation,
                Size = Vector2.one * 10
            };
            int count = skin.sharedMesh.triangles.Length / 3;
            var mask = Enumerable.Repeat(SkinnedMeshCutMaskMode.Cut, count).ToArray();
            using var sequence = new SkinnedMeshCutSequence(skin.sharedMesh);
            using (var first = sequence.Cut(settings, skin, skin, mask))
                Assert.That(first.Part != null && sequence.Remainder.subMeshCount == 2, Is.True);
            settings.Origin = skin.transform.TransformPoint(Vector3.back * .22f);
            settings.DetachPositive = false;
            using (var second = sequence.Cut(settings, skin, skin, mask))
                Assert.That(second.Part != null && sequence.Remainder.subMeshCount == 3, Is.True);
            Assert.That(sequence.Remainder.GetIndexCount(1), Is.Positive);
            Assert.That(sequence.Remainder.GetIndexCount(2), Is.Positive);
            Assert.That(skin.sharedMesh.subMeshCount, Is.EqualTo(1));
        }

        [Test]
        public void SequentialProtectedIslandsUseTheOriginalBrushNumbers()
        {
            var skin = skins[0];
            var mesh = skin.sharedMesh;
            var bindposes = mesh.bindposes;
            mesh.Clear();
            var vertices = new List<Vector3>();
            for (int i = 0; i < 3; i++)
            {
                var start = Vector3.right * (3 * i);
                vertices.Add(start);
                vertices.Add(start + Vector3.right);
                vertices.Add(start + Vector3.up);
            }
            mesh.SetVertices(vertices);
            mesh.SetTriangles(Enumerable.Range(0, 9).ToArray(), 0);
            mesh.RecalculateNormals();
            mesh.bindposes = bindposes;
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1f }, 9).ToArray();
            var settings = new SkinnedMeshCutEngine.Settings
            {
                Origin = skin.transform.TransformPoint(Vector3.forward * 10),
                Rotation = skin.transform.rotation, Size = Vector2.one
            };
            var part = SkinnedMeshCutMaskMode.KeepPart;
            var keep = SkinnedMeshCutMaskMode.KeepRemainder;
            using var sequence = new SkinnedMeshCutSequence(mesh);
            float FirstX(Mesh result) => result.vertices[result.GetTriangles(0)[0]].x;
            using (var first = sequence.Cut(settings, skin, skin, new[] { part, keep, keep }))
                Assert.That(FirstX(first.Part), Is.EqualTo(0));
            using (var unchanged = sequence.Cut(settings, skin, skin, new[] { keep, keep, keep }))
                Assert.That(unchanged.Part, Is.Null);
            using (var last = sequence.Cut(settings, skin, skin, new[] { keep, keep, part }))
                Assert.That(FirstX(last.Part), Is.EqualTo(6));
            Assert.That(FirstX(sequence.Remainder), Is.EqualTo(3));
            Assert.That(mesh.GetIndexCount(0), Is.EqualTo(9));
        }

        [Test]
        public void CompactSlotsPreserveOrderedIndicesAndMaterialBoundaries()
        {
            var mesh = skins[0].sharedMesh;
            mesh.subMeshCount = 4;
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(Array.Empty<int>(), 1);
            mesh.SetTriangles(new[] { 3, 4, 5 }, 2);
            mesh.SetTriangles(new[] { 6, 7, 8 }, 3);
            var material = new Material(Shader.Find("Hidden/InternalErrorShader"));
            owned.Add(material);
            var materials = SkinnedMeshCutExportMesh.CompactMaterialSlots(mesh, new[] { material, null, material, null });
            Assert.That(materials, Is.EqualTo(new[] { material, null }));
            Assert.That(mesh.GetTriangles(0), Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5 }));
            Assert.That(mesh.GetTriangles(1), Is.EqualTo(new[] { 6, 7, 8 }));
        }

        private SkinnedMeshRenderer CreateSkin(Transform parent, string name, float x)
        {
            var primitive = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Mesh mesh = Object.Instantiate(primitive.GetComponent<MeshFilter>().sharedMesh);
            Object.DestroyImmediate(primitive);
            owned.Add(mesh);
            var node = Child(parent, name);
            node.localPosition = Vector3.right * x;
            var skin = node.gameObject.AddComponent<SkinnedMeshRenderer>();
            skin.sharedMesh = mesh;
            skin.bones = new[] { bone };
            skin.rootBone = bone;
            mesh.bindposes = new[] { bone.worldToLocalMatrix * node.localToWorldMatrix };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { boneIndex0 = 0, weight0 = 1 }, mesh.vertexCount).ToArray();
            skin.sharedMaterials = new Material[] { null };
            return skin;
        }
    }
}
