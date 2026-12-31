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
        Func<object> readMain;
        Func<bool> readVisible;
        bool dirty;
        Component main;
        bool visible;
        float next;
        readonly HashSet<(int id, object mode, bool first)> seen = new HashSet<(int, object, bool)>();
        readonly CameraPasses passes = new CameraPasses();
        // Optional Camera2 integration. Only the registered output camera qualifies.
        Type camType;
        PropertyInfo output, config, mode;
        object firstPerson;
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
                if (mode != null && mode.PropertyType.IsEnum && Enum.IsDefined(mode.PropertyType, "FirstPerson"))
                    firstPerson = Enum.Parse(mode.PropertyType, "FirstPerson");
            }
            Camera.onPreCull += Before;
            Camera.onPostRender += After;
        }

        static Func<T> Getter<T>(object target, string name)
        {
            var method = target?.GetType().GetProperty(name, Flags)?.GetGetMethod(true);
            return method == null ? null : Delegate.CreateDelegate(typeof(Func<T>), target, method, false) as Func<T>;
        }

        void Changed(CustomAvatar.Avatar.SpawnedAvatar _) => dirty = true;

        // 5.4.1 through 5.4.10 register Camera directly. Newer releases
        // expose a tracker through PlayerAvatarManager instead.
        Type cameraMarker;
        static object ActiveManager(object owner) =>
            owner?.GetType().GetField("_activeCameraManager", Flags)?.GetValue(owner);

        void BindCamera()
        {
            var active = ActiveManager(manager);
            if (active == null)
            {
                if (cameraMarker == null)
                {
                    var assembly = typeof(PlayerAvatarManager).Assembly;
                    cameraMarker = assembly.GetType("CustomAvatar.Rendering.MainCamera")
                        ?? assembly.GetType("CustomAvatar.Rendering.CustomAvatarsMainCameraController");
                }
                if (cameraMarker != null)
                    foreach (var marker in FindObjectsOfType(cameraMarker))
                    {
                        active = ActiveManager(marker);
                        if (active != null) break;
                    }
            }
            readMain = Getter<object>(active, "current");
        }

        bool MatchesMain(Camera cam)
        {
            if (!main || main.gameObject != cam.gameObject) return false;
            if (main is Camera registered)
                return registered == cam && cameraMarker != null && cam.GetComponent(cameraMarker);
            return main.GetType().FullName == "CustomAvatar.Rendering.Cameras.MainCameraTracker";
        }

#if LEGACY_129
        // 5.3.2 has a plain managed player service. Only accept the player
        // instance it owns, never preview or remote avatars.
        static PlayerAvatarManager FindPlayer()
        {
            foreach (var player in FindObjectsOfType<CustomAvatar.Avatar.SpawnedAvatar>())
            {
                var input = player.input;
                if (input?.GetType().FullName != "CustomAvatar.Player.VRPlayerInputInternal") continue;
                var owner = input.GetType().GetField("_avatarManager", Flags)?.GetValue(input) as PlayerAvatarManager;
                if (owner != null && owner.currentlySpawnedAvatar == player) return owner;
            }
            return null;
        }
#endif

        void Refresh()
        {
#if LEGACY_129
            var found = FindPlayer();
            if (found != manager)
            {
                if (manager != null) manager.avatarChanged -= Changed;
                manager = found;
                if (manager == null) { ResetView(); return; }
#else
            if (!manager)
            {
                manager = FindObjectOfType<PlayerAvatarManager>();
                if (!manager) { ResetView(); return; }
#endif
                manager.avatarChanged += Changed;
                var t = typeof(PlayerAvatarManager);
                BindCamera();
                var settings = t.GetField("_settings", Flags)?.GetValue(manager);
                const string optionName = "isAvatarVisibleInFirstPerson";
                var option = settings?.GetType().GetProperty(optionName, Flags)?.GetValue(settings);
                readVisible = option is bool ? Getter<bool>(settings, optionName)
                    : Getter<bool>(option, "value") ?? Getter<bool>(option, "Value");
                if (readVisible == null)
                    Debug.LogWarning(Tag + "Cannot resolve first-person settings on this version.");
                dirty = true;
            }
            if (manager != null && (readMain == null || !main)) BindCamera();
            cameras.Clear();
            if (firstPerson != null && output != null)
                foreach (var obj in FindObjectsOfType(camType))
                    if (output.GetValue(obj) is Camera cam && cam) cameras[cam] = (Component)obj;
        }

        void ResetView()
        {
            passes.Reset(view);
            view?.Dispose();
            view = null;
            avatar = null;
            seen.Clear();
        }

        void CheckAvatar()
        {
            if (manager == null) return;
            var spawned = manager.currentlySpawnedAvatar;
            Transform root = spawned ? spawned.transform : null;
            if (!dirty && avatar == root && (view == null || (avatar && !view.NeedsRebuild()))) return;
            dirty = false;
            ResetView();
            avatar = root;
            if (!avatar) return;
            foreach (var animator in avatar.GetComponentsInChildren<Animator>(true))
            {
                if (!animator.avatar || !animator.avatar.isValid || !animator.isHuman) continue;
                var candidate = new HeadView(animator, transform);
                if (!candidate.Root) continue;
                view = candidate;
                view.Collect(avatar);
                Debug.Log(Tag + "Humanoid root=" + view.Root.name + " renderers=" + view.Parts.Count);
                return;
            }
            Debug.Log(Tag + "No Humanoid head, leaving avatar unchanged.");
        }

        void LateUpdate()
        {
            try
            {
                passes.Reset(view);
                if (Time.unscaledTime >= next) { next = Time.unscaledTime + .5f; Refresh(); }
                if (manager == null) { if (view != null) ResetView(); return; }
                CheckAvatar();
                main = readMain?.Invoke() as Component;
                visible = readVisible?.Invoke() == true;
            }
            catch (Exception e) { Fail(e); }
        }

        Component CameraOwner(Camera cam)
        {
            if (firstPerson == null || output == null) return null;
            if (!cameras.TryGetValue(cam, out var controller))
            {
                // New Camera2 cameras are children of Cam2. Validate the exact output
                // so a nested mirror never inherits its parent's mode.
                controller = cam.GetComponentInParent(camType);
                cameras[cam] = controller;
            }
            return controller && output.GetValue(controller) as Camera == cam ? controller : null;
        }

        void Before(Camera cam)
        {
            try
            {
                if (dirty && passes.Empty) CheckAvatar();
                if (view == null || !avatar || !cam) return;
                bool first = false;
                object kind = "external";
                if (cam.cameraType == CameraType.Game && !cam.orthographic)
                {
                    var controller = CameraOwner(cam);
                    if (controller)
                    {
                        var data = config.GetValue(controller);
                        kind = data == null ? null : mode.GetValue(data);
                        first = firstPerson.Equals(kind);
                    }
                    else if (MatchesMain(cam) &&
                        cam.stereoEnabled && (cam.cullingMask & (1 << HeadView.ThirdPerson)) == 0)
                    {
                        first = true;
                        kind = "HMD";
                    }
                }
                first = passes.Begin(view, cam, first, visible);
                if (seen.Add((cam.GetInstanceID(), kind, first)))
                    Debug.Log(Tag + (kind is string ? kind : "Camera2." + kind) + " camera=" + cam.name +
                        " first=" + first + " visible=" + visible + " stereo=" + cam.stereoEnabled +
                        " layerMask=" + cam.cullingMask);
            }
            catch (Exception e) { Fail(e); }
        }

        void After(Camera cam)
        {
            try { passes.End(view, cam); }
            catch (Exception e) { Fail(e); }
        }

        void Fail(Exception e) { Debug.LogException(e); enabled = false; }
        void OnDisable()
        {
            Camera.onPreCull -= Before;
            Camera.onPostRender -= After;
            if (manager != null) manager.avatarChanged -= Changed;
            ResetView();
        }
    }
}
