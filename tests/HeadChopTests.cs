using System;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEngine.Animations;
using Rycia.HeadChop;
using Object = UnityEngine.Object;

public static class HeadChopTests
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Verify(GameObject avatar)
    {
        var animator = avatar.GetComponentsInChildren<Animator>(true)
            .FirstOrDefault(a => a.avatar && a.avatar.isValid && a.isHuman);
        if (!animator) { Debug.Log("SKIP non-Humanoid"); return; }
        var host = new GameObject("TestHost");
        var head = animator.GetBoneTransform(HumanBodyBones.Head);
        Check(HeadView.SelectRoot(head, null, null, null) == head, "Missing neck fallback");
        Check(HeadView.SelectRoot(head, head.parent, head, null) == head, "Shared arm fallback");
        var hair = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        hair.transform.SetParent(head, false);
        var halo = Attachment(avatar.transform, head);
        var shoulder = Attachment(avatar.transform, animator.GetBoneTransform(HumanBodyBones.LeftUpperArm));
        var transforms = avatar.GetComponentsInChildren<Transform>(true);
        var original = transforms.Select(t => t.localToWorldMatrix).ToArray();
        var constraints = avatar.GetComponentsInChildren<Behaviour>(true).OfType<IConstraint>().ToArray();
        var settings = constraints.Select(c => (c.constraintActive, c.weight, c.sourceCount)).ToArray();
        using (var view = new HeadView(animator, host.transform))
        {
            Check(view.Root, "Missing head");
            view.Collect(avatar.transform);
            foreach (var part in view.Parts) part.Source.gameObject.layer = 10;
            view.Capture();
            view.Apply(true);
            Check(hair.GetComponent<Renderer>().forceRenderingOff, "Head attachment visible");
            Check(halo.forceRenderingOff && !shoulder.forceRenderingOff, "Constraint routing");
            int proxies = 0, changed = 0, intact = 0;
            foreach (var part in view.Parts)
            {
                var proxy = part.Proxy;
                if (!proxy || !part.Source.enabled) continue;
                var source = (SkinnedMeshRenderer)part.Source;
                Check(source.forceRenderingOff && !proxy.forceRenderingOff, "First-person routing");
                Check(proxy.sharedMesh.vertexCount == source.sharedMesh.vertexCount &&
                    proxy.sharedMesh.blendShapeCount == source.sharedMesh.blendShapeCount, "Mesh layout changed");
                var bones = source.bones;
                var replacement = proxy.bones;
                for (int i = 0; i < bones.Length; i++)
                    if (bones[i] && bones[i].IsChildOf(view.Root))
                        Check(replacement[i].localScale == Vector3.zero, "Uncut descendant");
                var a = new Mesh();
                var b = new Mesh();
                source.BakeMesh(a);
                proxy.BakeMesh(b);
                var av = a.vertices;
                var bv = b.vertices;
                var weights = source.sharedMesh.isReadable ? source.sharedMesh.boneWeights : null;
                for (int i = 0; i < av.Length; i++)
                {
                    var delta = (av[i] - bv[i]).sqrMagnitude;
                    Check(!float.IsNaN(delta) && !float.IsInfinity(delta), "Invalid vertex");
                    if (weights != null && weights.Length == av.Length)
                    {
                        var w = weights[i];
                        bool cut(int index, float weight) => weight > 0 && bones[index] != replacement[index];
                        if (!cut(w.boneIndex0, w.weight0) && !cut(w.boneIndex1, w.weight1) &&
                            !cut(w.boneIndex2, w.weight2) && !cut(w.boneIndex3, w.weight3))
                            Check(delta < 1e-8f, "Unrelated body vertex moved");
                    }
                    if (delta > 1e-8f) changed++; else intact++;
                }
                Object.DestroyImmediate(a);
                Object.DestroyImmediate(b);
                proxies++;
            }
            view.Apply(false);
            foreach (var part in view.Parts)
            {
                Check(part.Source.forceRenderingOff == part.OriginalOff, "Mirror restoration");
                Check(!part.Proxy || part.Proxy.forceRenderingOff, "Proxy leak");
            }
            view.Apply(true);
            view.Apply(false);
            for (int i = 0; i < transforms.Length; i++)
                Check(original[i] == transforms[i].localToWorldMatrix, "Rig changed");
            for (int i = 0; i < constraints.Length; i++)
                Check(settings[i].Equals((constraints[i].constraintActive, constraints[i].weight, constraints[i].sourceCount)), "Constraint changed");
            VerifyPasses(view, hair.GetComponent<Renderer>(), host);
            Debug.Log($"PASS root={view.Root.name} skins={proxies} changed={changed} intact={intact} constraints={constraints.Length}");
        }
        Check(host.transform.childCount == 0, "Leaked palette");
        VerifySkin(avatar, animator, host);
        Object.DestroyImmediate(halo.gameObject);
        Object.DestroyImmediate(shoulder.gameObject);
        Object.DestroyImmediate(hair);
        Object.DestroyImmediate(host);
    }

    static Renderer Attachment(Transform parent, Transform bone)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        go.transform.SetParent(parent, false);
        go.layer = HeadView.Visible;
        var c = go.AddComponent<PositionConstraint>();
        c.AddSource(new ConstraintSource { sourceTransform = bone, weight = 1 });
        c.translationAxis = Axis.X | Axis.Y | Axis.Z;
        c.weight = 1;
        c.constraintActive = true;
        return go.GetComponent<Renderer>();
    }

    static void VerifyPasses(HeadView view, Renderer hair, GameObject host)
    {
        var first = host.AddComponent<Camera>();
        var mirror = new GameObject("mirror").AddComponent<Camera>();
        var second = new GameObject("second").AddComponent<Camera>();
        var passes = new CameraPasses();
        first.nearClipPlane = .1f;
        mirror.nearClipPlane = .2f;
        second.nearClipPlane = .003f;
        for (int i = 0; i < 20; i++)
        {
            passes.Begin(view, first, true, true);
            Check(hair.forceRenderingOff, "Missing first-person cut");
            passes.Begin(view, mirror, false, true);
            Check(first.nearClipPlane == .005f && mirror.nearClipPlane == .2f, "Mirror clip isolation");
            Check(!hair.forceRenderingOff, "Mirror lost head");
            passes.Begin(view, second, true, true);
            Check(second.nearClipPlane == .003f, "Closer camera setting lost");
            Check(hair.forceRenderingOff, "Second camera lost cut");
            passes.End(view, second);
            Check(!hair.forceRenderingOff, "Mirror not restored");
            passes.End(view, mirror);
            Check(hair.forceRenderingOff, "Outer camera not restored");
            passes.End(view, first);
            Check(first.nearClipPlane == .1f, "Original near plane lost");
            Check(!hair.forceRenderingOff && passes.Empty, "Pass leaked");
        }
        passes.Begin(view, first, true, false);
        Check(!hair.forceRenderingOff && first.nearClipPlane == .1f, "Visibility option ignored");
        passes.End(view, first);
        first.cullingMask = 0;
        passes.Begin(view, first, true, true);
        Check(!hair.forceRenderingOff && first.nearClipPlane == .1f, "Camera mask ignored");
        passes.End(view, first);
        second.nearClipPlane = .08f;
        passes.Begin(view, second, true, true);
        passes.Begin(view, mirror, false, true);
        passes.Reset(view);
        Check(second.nearClipPlane == .08f && mirror.nearClipPlane == .2f, "Interrupted clip leak");
        passes.Begin(view, second, true, true);
        second.nearClipPlane = .04f;
        passes.End(view, second);
        Check(second.nearClipPlane == .04f, "Overwrote another camera adjustment");
        Check(!hair.forceRenderingOff && passes.Empty, "Interrupted render leaked");
        hair.forceRenderingOff = true;
        passes.Begin(view, second, true, true);
        passes.End(view, second);
        Check(hair.forceRenderingOff, "Lost another mod's state");
        hair.forceRenderingOff = false;
        Object.DestroyImmediate(mirror.gameObject);
        Object.DestroyImmediate(second.gameObject);
        Object.DestroyImmediate(first);
    }

    // A known four-vertex seam also exercises bundles whose mesh data is not readable.
    static void VerifySkin(GameObject avatar, Animator animator, GameObject host)
    {
        var skin = new GameObject("Seam").AddComponent<SkinnedMeshRenderer>();
        skin.gameObject.layer = HeadView.Visible;
        skin.transform.SetParent(avatar.transform, true);
        var head = animator.GetBoneTransform(HumanBodyBones.Head);
        var chest = animator.GetBoneTransform(HumanBodyBones.Hips);
        var mesh = new Mesh();
        var point = head.position + Vector3.up * .2f;
        var seam = point + Vector3.right * .02f;
        var shoulder = chest.position + Vector3.left * .15f;
        mesh.vertices = new[] { point, chest.position, seam, shoulder };
        mesh.triangles = new[] { 0, 1, 2, 1, 3, 2 };
        mesh.bindposes = new[] { head.worldToLocalMatrix, chest.worldToLocalMatrix };
        mesh.boneWeights = new[] {
            new BoneWeight { boneIndex0 = 0, weight0 = 1 },
            new BoneWeight { boneIndex0 = 1, weight0 = 1 },
            new BoneWeight { boneIndex0 = 0, weight0 = .5f, boneIndex1 = 1, weight1 = .5f },
            new BoneWeight { boneIndex0 = 1, weight0 = .9f, boneIndex1 = 0, weight1 = .1f }
        };
        mesh.AddBlendShapeFrame("Test", 100, new Vector3[4], null, null);
        skin.sharedMesh = mesh;
        skin.bones = new[] { head, chest };
        skin.rootBone = chest;
        var material = new Material(Shader.Find("Standard"));
        var baked = new Mesh();
        for (int i = 0; i < 3; i++)
        {
            if (i == 2) mesh.UploadMeshData(true);
            Mesh temporary;
            skin.sharedMaterial = null;
            skin.updateWhenOffscreen = i != 0;
            using (var view = new HeadView(animator, host.transform))
            {
                view.Collect(avatar.transform);
                var proxy = view.Parts.Single(p => p.Source == skin).Proxy;
                temporary = proxy.sharedMesh;
                Check(temporary != mesh && skin.sharedMesh == mesh, "Expected private first-person mesh");
                Check(!view.NeedsRebuild(), "Spurious rebuild");
                skin.sharedMaterial = material;
                skin.SetBlendShapeWeight(0, 25 + i);
                var block = new MaterialPropertyBlock();
                block.SetFloat("_Test", 10 + i);
                skin.SetPropertyBlock(block);
                block.SetFloat("_Test", 20 + i);
                skin.SetPropertyBlock(block, 0);
                if (i == 1) skin.updateWhenOffscreen = false;
                skin.localBounds = new Bounds(Vector3.zero, Vector3.one * (3 + i));
                view.Capture();
                view.Apply(true);
                Check(proxy.sharedMaterial == material, "Appearance stale");
                if (i == 2)
                {
                    Check(proxy.bounds == skin.bounds, "Automatic bounds stale");
                    view.Apply(false);
                    skin.bounds = new Bounds(Vector3.right * 12, Vector3.one * 3);
                    view.Apply(true);
                    Check(proxy.bounds == skin.bounds, "Second camera inherited stale bounds");
                    skin.ResetBounds();
                }
                else
                {
                    Check(proxy.localBounds == skin.localBounds, "Local bounds stale");
                    Check(proxy.bounds == skin.bounds, "World override survived switch to local bounds");
                }
                Check(proxy.GetBlendShapeWeight(0) == 25 + i, "Blendshape stale");
                proxy.GetPropertyBlock(block);
                Check(block.GetFloat("_Test") == 10 + i, "Global property block stale");
                proxy.GetPropertyBlock(block, 0);
                Check(block.GetFloat("_Test") == 20 + i, "Material property block stale");
                proxy.BakeMesh(baked);
                var v = baked.vertices;
                Check(Vector3.Distance(v[0], view.Root.position) < .0001f, "Head did not collapse");
                Check(Vector3.Distance(v[1], chest.position) < .0001f, "Body moved");
                Check(Vector3.Distance(v[2], (view.Root.position + seam) * .5f) < .0001f,
                    "Incorrect neck interpolation");
                Check(Vector3.Distance(v[3], shoulder) < .0001f, "Body-dominant vertex pulled into neck");
                Check(mesh.GetAllBoneWeights()[5].boneIndex == 0, "Original weights modified");
                skin.sharedMesh = null;
                Check(view.NeedsRebuild(), "Mesh replacement missed");
            }
            Check(!temporary, "Temporary mesh leaked");
            Check(!skin.forceRenderingOff && skin.transform.childCount == 0 && host.transform.childCount == 0,
                "Swap leaked renderer or palette");
            skin.sharedMesh = mesh;
        }
        Object.DestroyImmediate(skin.gameObject);
        Object.DestroyImmediate(material);
        Object.DestroyImmediate(mesh);
        Object.DestroyImmediate(baked);
    }
}
