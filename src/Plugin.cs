using System;
using System.Collections.Generic;
using System.Reflection;
using CustomAvatar.Player;
using IPA;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Rycia.HeadChop
{
    [Plugin(RuntimeOptions.SingleStartInit)]
    public sealed class Plugin
    {
        GameObject host;
        [OnStart] public void Start()
        {
            host = new GameObject("CustomAvatar HeadChop");
            Object.DontDestroyOnLoad(host);
            host.AddComponent<Controller>();
        }
        [OnExit] public void Exit() { if (host) Object.Destroy(host); }
    }

    public sealed class Controller : MonoBehaviour
    {
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        const string Tag = "[HeadChop] ";
        PlayerAvatarManager manager;
        Transform avatar;
        HeadView view;
        object settings, activeManager;
        Component main;
        PropertyInfo current, visibility, value;
        bool visible;
        float next;
        readonly HashSet<string> seen = new HashSet<string>();
        readonly Stack<(Camera camera, bool first)> stack = new Stack<(Camera, bool)>();
        // Optional Camera2 integration. Only the registered output camera qualifies.
        Type camType;
        PropertyInfo output, config, mode;
        readonly Dictionary<Camera, Component> cameras = new Dictionary<Camera, Component>();

        void Start()
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "Camera2") continue;
                camType = assembly.GetType("Camera2.Behaviours.Cam2");
                output = camType?.GetProperty("UCamera", Flags);
                config = camType?.GetProperty("settings", Flags);
                mode = config?.PropertyType.GetProperty("type", Flags);
            }
            Camera.onPreCull += Before;
            Camera.onPostRender += After;
        }

        void Refresh()
        {
            if (!manager)
            {
                manager = FindFirstObjectByType<PlayerAvatarManager>();
                if (!manager) return;
                var t = typeof(PlayerAvatarManager);
                activeManager = t.GetField("_activeCameraManager", Flags)?.GetValue(manager);
                current = activeManager?.GetType().GetProperty("current", Flags);
                settings = t.GetField("_settings", Flags)?.GetValue(manager);
                visibility = settings?.GetType().GetProperty("isAvatarVisibleInFirstPerson", Flags);
                value = visibility?.PropertyType.GetProperty("value", Flags)
                     ?? visibility?.PropertyType.GetProperty("Value", Flags);
            }
            var spawned = manager.currentlySpawnedAvatar;
            Transform root = spawned ? spawned.transform : null;
            if (avatar != root || (!avatar && view != null))
            {
                view?.Dispose();
                view = null;
                avatar = root;
                seen.Clear();
                if (avatar)
                {
                    foreach (var animator in avatar.GetComponentsInChildren<Animator>(true))
                    {
                        if (!animator.avatar || !animator.avatar.isValid || !animator.isHuman) continue;
                        var candidate = new HeadView(animator, transform);
                        if (!candidate.Root) continue;
                        view = candidate;
                        view.Collect(avatar);
                        Debug.Log(Tag + "Humanoid root=" + view.Root.name + " renderers=" + view.Parts.Count);
                        break;
                    }
                    if (view == null) Debug.Log(Tag + "No Humanoid head, leaving avatar unchanged.");
                }
            }
            cameras.Clear();
            if (camType != null && output != null && config != null && mode != null)
                foreach (var obj in FindObjectsByType(camType, FindObjectsSortMode.None))
                    if (output.GetValue(obj) is Camera cam && cam) cameras[cam] = (Component)obj;
        }

        void LateUpdate()
        {
            try
            {
                if (stack.Count > 0) { stack.Clear(); view?.Apply(false); }
                if (Time.unscaledTime >= next) { next = Time.unscaledTime + .5f; Refresh(); }
                main = current?.GetValue(activeManager) as Component;
                var option = visibility?.GetValue(settings);
                visible = option is bool b ? b : option != null && value?.GetValue(option) is bool show && show;
            }
            catch (Exception e) { Fail(e); }
        }

        void Before(Camera cam)
        {
            if (view == null || !avatar || !cam) return;
            try
            {
                bool first = false;
                string kind = "external";
                if (cam.cameraType == CameraType.Game && !cam.orthographic)
                {
                    if (cameras.TryGetValue(cam, out var controller) && controller)
                    {
                        var data = config.GetValue(controller);
                        var type = data == null ? null : mode.GetValue(data)?.ToString();
                        first = type == "FirstPerson";
                        kind = "Camera2." + type;
                    }
                    else if (main && main.gameObject == cam.gameObject &&
                        main.GetType().FullName == "CustomAvatar.Rendering.Cameras.MainCameraTracker" &&
                        cam.stereoEnabled && (cam.cullingMask & (1 << HeadView.ThirdPerson)) == 0)
                    {
                        first = true;
                        kind = "HMD";
                    }
                }
                first &= visible && (cam.cullingMask & (1 << HeadView.Visible)) != 0;
                if (stack.Count == 0) view.Capture();
                stack.Push((cam, first));
                view.Apply(first);
                if (seen.Add(kind + first + cam.GetInstanceID()))
                    Debug.Log(Tag + kind + " camera=" + cam.name + " first=" + first +
                        " visible=" + visible + " stereo=" + cam.stereoEnabled + " layerMask=" + cam.cullingMask);
            }
            catch (Exception e) { Fail(e); }
        }

        void After(Camera cam)
        {
            if (stack.Count == 0 || stack.Peek().camera != cam) return;
            stack.Pop();
            view?.Apply(stack.Count > 0 && stack.Peek().first);
        }

        void Fail(Exception e) { Debug.LogException(e); enabled = false; }
        void OnDisable()
        {
            Camera.onPreCull -= Before;
            Camera.onPostRender -= After;
            view?.Dispose();
            view = null;
        }
    }
}
