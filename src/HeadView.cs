using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Rycia.HeadChop
{
    // Never scale or reparent an animated transform. A second skin references
    // the same mesh and live body bones, substituting a collapsed head palette.
    public sealed class HeadView : IDisposable
    {
        public const int Visible = 10, ThirdPerson = 3;
        public readonly Transform Root;
        public readonly List<Part> Parts = new List<Part>();
        readonly Transform owner;
        readonly List<Transform> hidden = new List<Transform>();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        int synced = -1;

        public sealed class Part
        {
            public readonly Renderer Source;
            public readonly SkinnedMeshRenderer Proxy;
            public bool OriginalOff;
            public Part(Renderer source, SkinnedMeshRenderer proxy)
            {
                Source = source;
                Proxy = proxy;
                OriginalOff = source.forceRenderingOff;
            }
        }

        public HeadView(Animator animator, Transform owner)
        {
            this.owner = owner;
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            var neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            if (!head) return;
            Root = neck && head.IsChildOf(neck) ? neck : head;
            hidden.Add(Root);
            AddFaceBone(animator, HumanBodyBones.LeftEye);
            AddFaceBone(animator, HumanBodyBones.RightEye);
            AddFaceBone(animator, HumanBodyBones.Jaw);
            // Prefer Head alone on unusual skeletons where the neck also parents arms.
            if (UnderRoot(animator.GetBoneTransform(HumanBodyBones.LeftUpperArm)) ||
                UnderRoot(animator.GetBoneTransform(HumanBodyBones.RightUpperArm)))
            {
                Root = head;
                hidden[0] = head;
            }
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

        Transform collapsed;
        public void Collect(Transform avatar)
        {
            if (!Root) return;
            collapsed = new GameObject("HeadChop palette").transform;
            collapsed.SetParent(owner, false);
            collapsed.localScale = Vector3.zero;
            collapsed.position = Root.position;
            foreach (var renderer in avatar.GetComponentsInChildren<Renderer>(true))
            {
                var source = renderer as SkinnedMeshRenderer;
                if (source && source.sharedMesh)
                {
                    var bones = source.bones;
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
                        Parts.Add(new Part(source, proxy));
                        proxy.sharedMesh = source.sharedMesh;
                        proxy.rootBone = source.rootBone;
                        proxy.bones = bones;
                        proxy.quality = source.quality;
                        proxy.localBounds = source.localBounds;
                        proxy.sharedMaterials = source.sharedMaterials;
                        proxy.shadowCastingMode = ShadowCastingMode.Off;
                        proxy.receiveShadows = source.receiveShadows;
                        proxy.lightProbeUsage = source.lightProbeUsage;
                        proxy.probeAnchor = source.probeAnchor;
                        proxy.renderingLayerMask = source.renderingLayerMask;
                        proxy.sortingLayerID = source.sortingLayerID;
                        proxy.sortingOrder = source.sortingOrder;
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
                var source = part.Source;
                var proxy = part.Proxy;
                bool use = first && source && source.enabled && !part.OriginalOff &&
                    (source.gameObject.layer == ThirdPerson || source.gameObject.layer == Visible);
                if (proxy)
                {
                    var skin = (SkinnedMeshRenderer)source;
                    use = use && skin.sharedMesh && skin.sharedMesh == proxy.sharedMesh;
                    if (use && sync)
                    {
                        for (int j = 0; j < skin.sharedMesh.blendShapeCount; j++)
                        {
                            float w = skin.GetBlendShapeWeight(j);
                            if (proxy.GetBlendShapeWeight(j) != w) proxy.SetBlendShapeWeight(j, w);
                        }
                        skin.GetPropertyBlock(block);
                        proxy.SetPropertyBlock(block);
                    }
                    proxy.forceRenderingOff = !use;
                    if (use) proxy.gameObject.layer = Visible;
                }
                if (source) source.forceRenderingOff = use || part.OriginalOff;
            }
            if (sync) synced = Time.frameCount;
        }

        public void Dispose()
        {
            Apply(false);
            foreach (var part in Parts)
                if (part.Proxy) Remove(part.Proxy.gameObject);
            if (collapsed) Remove(collapsed.gameObject);
            Parts.Clear();
        }

        static void Remove(GameObject go)
        {
            if (Application.isPlaying) Object.Destroy(go);
            else Object.DestroyImmediate(go);
        }
    }
}
