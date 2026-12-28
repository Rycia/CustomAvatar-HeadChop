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
        var hair = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        hair.transform.SetParent(head, false);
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
            int proxies = 0, changed = 0, intact = 0;
            foreach (var part in view.Parts)
            {
                var proxy = part.Proxy;
                if (!proxy || !part.Source.enabled) continue;
                var source = (SkinnedMeshRenderer)part.Source;
                Check(source.forceRenderingOff && !proxy.forceRenderingOff, "First-person routing");
                Check(proxy.sharedMesh == source.sharedMesh, "Mesh was copied");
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
                for (int i = 0; i < av.Length; i++)
                {
                    var delta = (av[i] - bv[i]).sqrMagnitude;
                    Check(!float.IsNaN(delta) && !float.IsInfinity(delta), "Invalid vertex");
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
            Debug.Log($"PASS root={view.Root.name} skins={proxies} changed={changed} intact={intact} constraints={constraints.Length}");
        }
        Object.DestroyImmediate(hair);
        Object.DestroyImmediate(host);
    }
}
