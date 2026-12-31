using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Collections;
using UnityEngine.Rendering;
using UnityEngine.Animations;
using Object = UnityEngine.Object;

namespace Rycia.HeadChop
{
    // Never scale or reparent an animated transform. A second skin references
    // the original live body bones, substituting a collapsed head palette.
    public sealed class HeadView : IDisposable
    {
        public const int Visible = 10, ThirdPerson = 3;
        public readonly Transform Root;
        public readonly List<Part> Parts = new List<Part>();
        readonly Transform owner;
        readonly Animator animator;
        readonly List<Transform> hidden = new List<Transform>();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        readonly List<Material> materials = new List<Material>();
        readonly List<(SkinnedMeshRenderer skin, Mesh mesh)> watched = new List<(SkinnedMeshRenderer, Mesh)>();
        int synced = -1;

        public sealed class Part
        {
            public readonly Renderer Source;
            public readonly SkinnedMeshRenderer Proxy;
            public bool OriginalOff;
            internal readonly List<Material> Materials = new List<Material>();
            internal readonly float[] Weights;
            internal bool HadBlock;
            internal bool Applied;
            internal bool WorldBounds;
            internal readonly Mesh OriginalMesh;
            internal Mesh OwnedMesh;

            public Part(Renderer source, SkinnedMeshRenderer proxy)
            {
                Source = source;
                Proxy = proxy;
                if (proxy)
                {
                    OriginalMesh = ((SkinnedMeshRenderer)source).sharedMesh;
                    Weights = new float[OriginalMesh.blendShapeCount];
                }
                OriginalOff = source.forceRenderingOff;
            }
        }

        public HeadView(Animator animator, Transform owner)
        {
            this.owner = owner;
            this.animator = animator;
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            var neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            if (!head) return;
            Root = SelectRoot(head, neck, animator.GetBoneTransform(HumanBodyBones.LeftUpperArm),
                animator.GetBoneTransform(HumanBodyBones.RightUpperArm));
            hidden.Add(Root);
            AddFaceBone(animator, HumanBodyBones.LeftEye);
            AddFaceBone(animator, HumanBodyBones.RightEye);
            AddFaceBone(animator, HumanBodyBones.Jaw);
        }

        public static Transform SelectRoot(Transform head, Transform neck, Transform leftArm, Transform rightArm)
        {
            if (!neck || !head.IsChildOf(neck) || (leftArm && leftArm.IsChildOf(neck)) ||
                (rightArm && rightArm.IsChildOf(neck))) return head;
            return neck;
        }

        void AddFaceBone(Animator animator, HumanBodyBones slot)
        {
            var t = animator.GetBoneTransform(slot);
            if (t) hidden.Add(t);
        }

        bool UnderRoot(Transform t)
        {
            if (!t) return false;
            foreach (var root in hidden)
                if (t.IsChildOf(root)) return true;
            return false;
        }

        // A rotation or aim constraint alone does not make an object a head accessory.
        // Never infer a cut through a mapped body bone, even on a custom rig.
        void CollectAttachments(Transform avatar)
        {
            var body = new HashSet<Transform>();
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                var t = animator.GetBoneTransform((HumanBodyBones)i);
                if (!t || UnderRoot(t)) continue;
                for (; t && t != avatar.parent; t = t.parent) body.Add(t);
            }
            var constraints = avatar.GetComponentsInChildren<Behaviour>(true);
            bool added;
            do
            {
                added = false;
                foreach (var b in constraints)
                {
                    if (!(b is ParentConstraint || b is PositionConstraint) || !b.enabled ||
                        body.Contains(b.transform) || UnderRoot(b.transform)) continue;
                    var c = (IConstraint)b;
                    if (!c.constraintActive || c.weight < .999f) continue;
                    var axes = b is ParentConstraint pc ? pc.translationAxis : ((PositionConstraint)b).translationAxis;
                    if (axes != (Axis.X | Axis.Y | Axis.Z)) continue;
                    float sum = 0;
                    for (int i = 0; i < c.sourceCount; i++)
                    {
                        var source = c.GetSource(i);
                        if (source.weight == 0) continue;
                        if (!UnderRoot(source.sourceTransform)) { sum = 0; break; }
                        sum += source.weight;
                    }
                    if (sum < .999f) continue;
                    hidden.Add(b.transform);
                    added = true;
                }
            } while (added);
        }

        public bool NeedsRebuild()
        {
            if (!Root) return true;
            foreach (var entry in watched)
                if (!entry.skin || entry.skin.sharedMesh != entry.mesh) return true;
            foreach (var part in Parts)
                if (!part.Source || (part.Weights != null && !part.Proxy)) return true;
            return false;
        }

        // Retain small head/neck influences on body vertices. Give those weights
        // a duplicate live palette slot so that their bind poses, deformation
        // and other weights stay intact while head vertices still collapse.
        static Mesh ProtectBody(Part part, Transform[] original, ref Transform[] palette)
        {
            const float bodyLimit = .25f;
            var mesh = part.OriginalMesh;
            var counts = mesh.GetBonesPerVertex();
            var weights = mesh.GetAllBoneWeights();
            if (counts.Length != mesh.vertexCount || weights.Length == 0) return mesh;

            int[] slots = null;
            int next = palette.Length;
            NativeArray<BoneWeight1> adjusted = default;
            try
            {
                int start = 0;
                for (int v = 0; v < counts.Length; v++)
                {
                    int end = start + counts[v];
                    float hiddenWeight = 0;
                    for (int j = start; j < end; j++)
                    {
                        var w = weights[j];
                        if ((uint)w.boneIndex >= original.Length) return mesh;
                        if (!ReferenceEquals(original[w.boneIndex], palette[w.boneIndex]))
                            hiddenWeight += w.weight;
                    }
                    if (hiddenWeight > 0 && hiddenWeight <= bodyLimit)
                    {
                        if (slots == null)
                        {
                            slots = new int[original.Length];
                            adjusted = new NativeArray<BoneWeight1>(weights, Allocator.Temp);
                        }
                        for (int j = start; j < end; j++)
                        {
                            var w = weights[j];
                            int index = w.boneIndex;
                            if (ReferenceEquals(original[index], palette[index])) continue;
                            if (slots[index] == 0) slots[index] = next++;
                            w.boneIndex = slots[index];
                            adjusted[j] = w;
                        }
                    }
                    start = end;
                }
                if (slots == null) return mesh;
                var poses = mesh.bindposes;
                if (poses.Length != original.Length) return mesh;
                var expanded = new Transform[next];
                Array.Copy(palette, expanded, palette.Length);
                Array.Resize(ref poses, next);
                for (int i = 0; i < slots.Length; i++)
                {
                    if (slots[i] == 0) continue;
                    poses[slots[i]] = poses[i];
                    expanded[slots[i]] = original[i];
                }
                // Do not hold Unity-owned weight buffers across a mesh write.
                using var copiedCounts = new NativeArray<byte>(counts, Allocator.Temp);
                var copy = part.OwnedMesh = Object.Instantiate(mesh);
                copy.bindposes = poses;
                copy.SetBoneWeights(copiedCounts, adjusted);
                palette = expanded;
                return copy;
            }
            finally
            {
                if (adjusted.IsCreated) adjusted.Dispose();
            }
        }

        Transform collapsed;
        public void Collect(Transform avatar)
        {
            if (!Root) return;
            CollectAttachments(avatar);
            collapsed = new GameObject("HeadChop palette").transform;
            collapsed.SetParent(owner, false);
            collapsed.localScale = Vector3.zero;
            collapsed.position = Root.position;
            foreach (var renderer in avatar.GetComponentsInChildren<Renderer>(true))
            {
                var source = renderer as SkinnedMeshRenderer;
                if (source) watched.Add((source, source.sharedMesh));
                if (source && source.sharedMesh)
                {
                    var bones = source.bones;
                    var original = (Transform[])bones.Clone();
                    int cut = 0, live = 0;
                    for (int i = 0; i < bones.Length; i++)
                    {
                        if (!bones[i]) continue;
                        if (UnderRoot(bones[i])) { bones[i] = collapsed; cut++; }
                        else live++;
                    }
                    if (cut > 0 && live > 0)
                    {
                        var go = new GameObject("HeadChop skin");
                        go.layer = Visible;
                        // Identity child preserves the source matrix, including non-uniform scale.
                        go.transform.SetParent(source.transform, false);
                        var proxy = go.AddComponent<SkinnedMeshRenderer>();
                        proxy.forceRenderingOff = true;
                        var part = new Part(source, proxy);
                        Parts.Add(part);
                        try { proxy.sharedMesh = ProtectBody(part, original, ref bones); }
                        catch (Exception e)
                        {
                            Debug.LogWarning("[HeadChop] Unable to remap " + source.name + ": " + e);
                            proxy.sharedMesh = part.OriginalMesh;
                        }
                        proxy.rootBone = source.rootBone;
                        proxy.bones = bones;
                        proxy.shadowCastingMode = ShadowCastingMode.Off;
                        SyncAppearance(part, source);
                        continue;
                    }
                    if (cut > 0 || UnderRoot(source.rootBone))
                    {
                        Parts.Add(new Part(source, null));
                        continue;
                    }
                }
                if (UnderRoot(renderer.transform)) Parts.Add(new Part(renderer, null));
            }
        }

        void SyncAppearance(Part part, SkinnedMeshRenderer skin)
        {
            var proxy = part.Proxy;
            skin.GetSharedMaterials(materials);
            bool changed = materials.Count != part.Materials.Count;
            for (int i = 0; !changed && i < materials.Count; i++)
                changed = materials[i] != part.Materials[i];
            if (changed)
            {
                part.Materials.Clear();
                part.Materials.AddRange(materials);
                proxy.sharedMaterials = materials.ToArray();
            }

            bool hasBlock = skin.HasPropertyBlock();
            if (hasBlock || part.HadBlock)
            {
                skin.GetPropertyBlock(block);
                proxy.SetPropertyBlock(block.isEmpty ? null : block);
                for (int i = 0; i < materials.Count; i++)
                {
                    skin.GetPropertyBlock(block, i);
                    proxy.SetPropertyBlock(block.isEmpty ? null : block, i);
                }
            }
            part.HadBlock = hasBlock;

            if (proxy.rootBone != skin.rootBone) proxy.rootBone = skin.rootBone;
            SyncBounds(part, skin);
            if (proxy.quality != skin.quality) proxy.quality = skin.quality;
            if (proxy.receiveShadows != skin.receiveShadows) proxy.receiveShadows = skin.receiveShadows;
            if (proxy.lightProbeUsage != skin.lightProbeUsage) proxy.lightProbeUsage = skin.lightProbeUsage;
            if (proxy.reflectionProbeUsage != skin.reflectionProbeUsage) proxy.reflectionProbeUsage = skin.reflectionProbeUsage;
            if (proxy.probeAnchor != skin.probeAnchor) proxy.probeAnchor = skin.probeAnchor;
            if (proxy.renderingLayerMask != skin.renderingLayerMask) proxy.renderingLayerMask = skin.renderingLayerMask;
            if (proxy.sortingLayerID != skin.sortingLayerID) proxy.sortingLayerID = skin.sortingLayerID;
            if (proxy.sortingOrder != skin.sortingOrder) proxy.sortingOrder = skin.sortingOrder;
            if (proxy.allowOcclusionWhenDynamic != skin.allowOcclusionWhenDynamic)
                proxy.allowOcclusionWhenDynamic = skin.allowOcclusionWhenDynamic;
        }

        static void SyncBounds(Part part, SkinnedMeshRenderer skin)
        {
            var proxy = part.Proxy;
#if LEGACY_129
            // Unity 2019 only exposes local bounds on skinned renderers.
            var local = skin.localBounds;
            if (proxy.localBounds != local) proxy.localBounds = local;
#else
            // Reading localBounds can force expensive recomputation on every
            // access for updateWhenOffscreen meshes. Reuse Unity's world culling
            // box for these skins and refresh it before each first-person camera.
            var world = skin.updateWhenOffscreen ? skin.bounds : default;
            if (world.size.sqrMagnitude > 0)
            {
                proxy.bounds = world;
                part.WorldBounds = true;
            }
            else
            {
                if (part.WorldBounds)
                {
                    proxy.ResetBounds();
                    part.WorldBounds = false;
                }
                var local = skin.localBounds;
                if (proxy.localBounds != local) proxy.localBounds = local;
            }
#endif
        }

        public void Capture()
        {
            foreach (var part in Parts)
                if (part.Source) part.OriginalOff = part.Source.forceRenderingOff;
        }

        public void Apply(bool first)
        {
            if (!Root) first = false;
            bool sync = first && synced != Time.frameCount;
            if (sync) collapsed.position = Root.position;
            foreach (var part in Parts)
            {
                if (!first && !part.Applied) continue;
                var source = part.Source;
                var proxy = part.Proxy;
                bool use = first && source && source.enabled && !part.OriginalOff;
                if (use)
                {
                    int layer = source.gameObject.layer;
                    use = layer == ThirdPerson || layer == Visible;
                }
                if (part.Weights != null)
                {
                    var skin = (SkinnedMeshRenderer)source;
                    use = use && proxy && skin.sharedMesh == part.OriginalMesh && proxy.sharedMesh;
                    if (use && sync)
                    {
                        SyncAppearance(part, skin);
                        for (int j = 0; j < part.Weights.Length; j++)
                        {
                            float w = skin.GetBlendShapeWeight(j);
                            if (part.Weights[j] == w) continue;
                            proxy.SetBlendShapeWeight(j, w);
                            part.Weights[j] = w;
                        }
                    }
                    // World bounds overrides do not follow transform changes between cameras.
                    else if (use && part.WorldBounds) SyncBounds(part, skin);
                    if (proxy && use && proxy.gameObject.layer != Visible) proxy.gameObject.layer = Visible;
                }
                if (use == part.Applied) continue;
                // Mark before writes so a failing render callback can always unwind.
                if (use) part.Applied = true;
                if (proxy) proxy.forceRenderingOff = !use;
                if (source) source.forceRenderingOff = use || part.OriginalOff;
                part.Applied = use;
            }
            if (sync) synced = Time.frameCount;
        }

        public void Dispose()
        {
            Apply(false);
            foreach (var part in Parts)
                if (part.Proxy)
                {
                    // Destroy is deferred in play mode. Keep old proxies out of a same-frame rescan.
                    part.Proxy.transform.SetParent(owner, false);
                    Remove(part.Proxy.gameObject);
                }
            foreach (var part in Parts)
                if (part.OwnedMesh) Remove(part.OwnedMesh);
            if (collapsed) Remove(collapsed.gameObject);
            Parts.Clear();
            watched.Clear();
        }

        static void Remove(Object go)
        {
            if (Application.isPlaying) Object.Destroy(go);
            else Object.DestroyImmediate(go);
        }
    }

    public sealed class CameraPasses
    {
        const float NearLimit = 0.005f;
        readonly Stack<(Camera camera, bool first, float restoreNear)> stack =
            new Stack<(Camera, bool, float)>();
        public bool Empty => stack.Count == 0;

        public bool Begin(HeadView view, Camera camera, bool requested, bool visible)
        {
            bool first = requested && visible && (camera.cullingMask & (1 << HeadView.Visible)) != 0;
            if (Empty) view.Capture();
            // Only borrow the near plane for this render. Leave closer settings alone.
            float near = first && view.Root && view.Parts.Count != 0 ? camera.nearClipPlane : 0f;
            stack.Push((camera, first, near > NearLimit ? near : 0f));
            if (near > NearLimit) camera.nearClipPlane = NearLimit;
            view.Apply(first);
            return first;
        }

        public void End(HeadView view, Camera camera)
        {
            if (Empty || stack.Peek().camera != camera) return;
            Pop();
            view.Apply(!Empty && stack.Peek().first);
        }

        void Pop()
        {
            var pass = stack.Pop();
            if (pass.restoreNear > 0f && pass.camera && pass.camera.nearClipPlane == NearLimit)
                pass.camera.nearClipPlane = pass.restoreNear;
        }

        public void Reset(HeadView view)
        {
            if (Empty) return;
            while (!Empty) Pop();
            view?.Apply(false);
        }
    }
}
