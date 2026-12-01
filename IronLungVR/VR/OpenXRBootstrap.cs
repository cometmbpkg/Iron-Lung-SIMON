using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.XR;

namespace IronLungVR.VR
{
    public static class OpenXRBootstrap
    {
        private const string LibraryName = "UnityOpenXR";

        public static bool IsInitialized { get; private set; }
        public static bool IsRunning { get; private set; }
        public static string RuntimeName { get; private set; } = "";
        public static bool IsPalmPoseEnabled { get; private set; }
        public static bool IsTouchProEnabled { get; private set; }
        public static bool IsTouchPlusEnabled { get; private set; }
        public static XRDisplaySubsystem DisplaySubsystem { get; private set; }
        public static XRInputSubsystem InputSubsystem { get; private set; }

        private static NativeEvent _currentEvent = NativeEvent.XrIdle;
        private static bool _callbacksRegistered;
        private static bool _started;
        private static bool _startRequested;
        private static double _lastPollTime;
        private static byte[] _serializedActionMaps;

        private static ReceiveNativeEventDelegate _nativeEventDelegate;

        private enum RenderMode
        {
            MultiPass = 0,
            SinglePassInstanced = 1
        }

        private enum DepthSubmissionMode
        {
            None = 0,
            Depth16Bit = 1,
            Depth24Bit = 2
        }

        private enum ActionType
        {
            Binary = 0,
            Axis1D = 1,
            Axis2D = 2,
            Pose = 3,
            Vibrate = 4
        }

        private enum NativeEvent
        {
            XrSetupConfigValues = 0,
            XrSystemIdChanged,
            XrInstanceChanged,
            XrSessionChanged,
            XrBeginSession,
            XrSessionStateChanged,
            XrChangedSpaceApp,
            XrEndSession,
            XrDestroySession,
            XrDestroyInstance,
            XrIdle,
            XrReady,
            XrSynchronized,
            XrVisible,
            XrFocused,
            XrStopping,
            XrExiting,
            XrLossPending,
            XrInstanceLossPending,
            XrRestartRequested
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ReceiveNativeEventDelegate(NativeEvent e, ulong payload);

        [DllImport(LibraryName, EntryPoint = "main_LoadOpenXRLibrary", CharSet = CharSet.Ansi)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool Internal_LoadOpenXRLibrary(string loaderPath);

        [DllImport(LibraryName, EntryPoint = "NativeConfig_GetProcAddressPtr")]
        private static extern IntPtr Internal_GetProcAddressPtr([MarshalAs(UnmanagedType.U1)] bool loaderDefault);

        [DllImport(LibraryName, EntryPoint = "NativeConfig_SetProcAddressPtrAndLoadStage1")]
        private static extern void Internal_SetProcAddressPtrAndLoadStage1(IntPtr func);

        [DllImport(LibraryName, EntryPoint = "main_UnloadOpenXRLibrary")]
        private static extern void Internal_UnloadOpenXRLibrary();

        [DllImport(LibraryName, EntryPoint = "NativeConfig_SetCallbacks")]
        private static extern void Internal_SetCallbacks(ReceiveNativeEventDelegate callback);

        [DllImport(LibraryName, EntryPoint = "NativeConfig_SetApplicationInfo", CharSet = CharSet.Ansi)]
        private static extern void Internal_SetApplicationInfo(string applicationName, uint applicationVersion, uint engineVersion);

        [DllImport(LibraryName, EntryPoint = "NativeConfig_SetRenderMode")]
        private static extern void Internal_SetRenderMode(RenderMode renderMode);

        [DllImport(LibraryName, EntryPoint = "NativeConfig_SetDepthSubmissionMode")]
        private static extern void Internal_SetDepthSubmissionMode(DepthSubmissionMode depthSubmissionMode);

        [DllImport(LibraryName, EntryPoint = "session_InitializeSession")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool Internal_InitializeSession();

        [DllImport(LibraryName, EntryPoint = "session_CreateSessionIfNeeded")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool Internal_CreateSessionIfNeeded();

        [DllImport(LibraryName, EntryPoint = "session_BeginSession")]
        private static extern void Internal_BeginSession();

        [DllImport(LibraryName, EntryPoint = "session_EndSession")]
        private static extern void Internal_EndSession();

        [DllImport(LibraryName, EntryPoint = "session_DestroySession")]
        private static extern void Internal_DestroySession();

        [DllImport(LibraryName, EntryPoint = "messagepump_PumpMessageLoop")]
        private static extern void Internal_PumpMessageLoop();

        [DllImport(LibraryName, EntryPoint = "Input_SendActionDataToProvider")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool Input_SendActionDataToProvider([MarshalAs(UnmanagedType.LPArray)] byte[] actionMapData, uint actionMapDataLength);

        [DllImport(LibraryName, EntryPoint = "Input_CreateActionsAndSuggestedBindings")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool Input_CreateActionsAndSuggestedBindings();

        [DllImport(LibraryName, EntryPoint = "Input_AttachActionSetsToSession")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool Input_AttachActionSetsToSession();

        [DllImport(LibraryName, EntryPoint = "Input_InstanceHasChanged")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool Input_InstanceHasChanged();

        [DllImport(LibraryName, EntryPoint = "unity_ext_RequestEnableExtensionString", CharSet = CharSet.Ansi)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool Internal_RequestEnableExtensionString(string extensionString);

        [DllImport(LibraryName, EntryPoint = "unity_ext_IsExtensionEnabled", CharSet = CharSet.Ansi)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool Internal_IsExtensionEnabled(string extensionString);

        [DllImport(LibraryName, EntryPoint = "NativeConfig_GetRuntimeName")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool Internal_GetRuntimeName(out IntPtr runtimeNamePtr);

        [DllImport(LibraryName, EntryPoint = "Internal_StringToPath")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool Internal_StringToPath([MarshalAs(UnmanagedType.LPStr)] string str, out ulong pathId);

        [DllImport(LibraryName, EntryPoint = "Internal_PathToString")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool Internal_PathToString(ulong pathId, out IntPtr path);

        [DllImport(LibraryName, EntryPoint = "Internal_GetCurrentInteractionProfile")]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool Internal_GetCurrentInteractionProfile(ulong pathId, out ulong interactionProfile);

        public static string GetCurrentInteractionProfile(string userPath)
        {
            if (!IsRunning) return "";
            try
            {
                if (!Internal_StringToPath(userPath, out ulong pathId) || pathId == 0) return "";
                if (!Internal_GetCurrentInteractionProfile(pathId, out ulong profilePathId) || profilePathId == 0) return "";
                if (!Internal_PathToString(profilePathId, out IntPtr strPtr) || strPtr == IntPtr.Zero) return "";
                return Marshal.PtrToStringAnsi(strPtr) ?? "";
            }
            catch
            {
                return "";
            }
        }

        private class DeviceConfig
        {
            public InputDeviceCharacteristics characteristics;
            public string userPath;
        }

        private class ActionBinding
        {
            public string interactionProfileName;
            public string interactionPath;
            public List<string> userPaths;
        }

        private class ActionConfig
        {
            public string name;
            public string localizedName;
            public ActionType type;
            public List<string> usages;
            public List<ActionBinding> bindings;
        }

        private class ActionMapConfig
        {
            public string name;
            public string localizedName;
            public string desiredInteractionProfile;
            public string manufacturer;
            public string serialNumber;
            public List<DeviceConfig> deviceInfos;
            public List<ActionConfig> actions;
        }

        private static byte[] BuildSerializedActionMaps(bool includePalmPose, bool includeTouchPro, bool includeTouchPlus)
        {
            const string left = "/user/hand/left";
            const string right = "/user/hand/right";
            string palmPath = includePalmPose ? "/input/palm_ext/pose" : null;

            var leftChars = InputDeviceCharacteristics.HeldInHand | InputDeviceCharacteristics.TrackedDevice | InputDeviceCharacteristics.Controller | InputDeviceCharacteristics.Left;
            var rightChars = InputDeviceCharacteristics.HeldInHand | InputDeviceCharacteristics.TrackedDevice | InputDeviceCharacteristics.Controller | InputDeviceCharacteristics.Right;

            var bothDevices = new List<DeviceConfig>
            {
                new DeviceConfig { characteristics = leftChars, userPath = left },
                new DeviceConfig { characteristics = rightChars, userPath = right }
            };

            var maps = new List<ActionMapConfig>();

            ActionMapConfig BuildTouchMap(string mapName, string locName, string profile, string mfg) =>
                BuildStandardMap(
                    mapName, locName, profile, mfg, bothDevices,
                    thumbstick: "/input/thumbstick",
                    thumbClick: "/input/thumbstick/click",
                    trigger: "/input/trigger/value",
                    triggerBtn: "/input/trigger/value",
                    grip: "/input/squeeze/value",
                    gripBtn: "/input/squeeze/value",
                    primaryLeft: "/input/x/click",
                    primaryRight: "/input/a/click",
                    secondaryLeft: "/input/y/click",
                    secondaryRight: "/input/b/click",
                    menuLeft: "/input/menu/click",
                    gripPose: "/input/grip/pose",
                    aimPose: "/input/aim/pose",
                    palmPose: palmPath,
                    haptic: "/output/haptic");

            if (includeTouchPro)
                maps.Add(BuildTouchMap("touchpro", "Meta Quest Pro Controller", "/interaction_profiles/facebook/touch_controller_pro", "Meta"));
            if (includeTouchPlus)
                maps.Add(BuildTouchMap("touchplus", "Meta Quest 3 Touch Plus Controller", "/interaction_profiles/meta/touch_controller_plus", "Meta"));
            maps.Add(BuildTouchMap("oculustouch", "Oculus Touch Controller", "/interaction_profiles/oculus/touch_controller", "Oculus"));

            maps.Add(BuildStandardMap(
                "valveindex", "Valve Index Controller", "/interaction_profiles/valve/index_controller", "Valve", bothDevices,
                thumbstick: "/input/thumbstick",
                thumbClick: "/input/thumbstick/click",
                trigger: "/input/trigger/value",
                triggerBtn: "/input/trigger/click",
                grip: "/input/squeeze/value",
                gripBtn: "/input/squeeze/force",
                primaryLeft: "/input/a/click",
                primaryRight: "/input/a/click",
                secondaryLeft: "/input/b/click",
                secondaryRight: "/input/b/click",
                menuLeft: "/input/system/click",
                gripPose: "/input/grip/pose",
                aimPose: "/input/aim/pose",
                palmPose: palmPath,
                haptic: "/output/haptic"));

            maps.Add(BuildStandardMap(
                "htcvive", "HTC Vive Controller", "/interaction_profiles/htc/vive_controller", "HTC", bothDevices,
                thumbstick: "/input/trackpad",
                thumbClick: "/input/trackpad/click",
                trigger: "/input/trigger/value",
                triggerBtn: "/input/trigger/click",
                grip: null,
                gripBtn: "/input/squeeze/click",
                primaryLeft: "/input/menu/click",
                primaryRight: "/input/menu/click",
                secondaryLeft: null,
                secondaryRight: null,
                menuLeft: "/input/menu/click",
                gripPose: "/input/grip/pose",
                aimPose: "/input/aim/pose",
                palmPose: palmPath,
                haptic: "/output/haptic"));

            maps.Add(BuildStandardMap(
                "microsoftmotion", "WMR Controller", "/interaction_profiles/microsoft/motion_controller", "Microsoft", bothDevices,
                thumbstick: "/input/thumbstick",
                thumbClick: "/input/thumbstick/click",
                trigger: "/input/trigger/value",
                triggerBtn: "/input/trigger/value",
                grip: null,
                gripBtn: "/input/squeeze/click",
                primaryLeft: "/input/trackpad/click",
                primaryRight: "/input/trackpad/click",
                secondaryLeft: null,
                secondaryRight: null,
                menuLeft: "/input/menu/click",
                gripPose: "/input/grip/pose",
                aimPose: "/input/aim/pose",
                palmPose: palmPath,
                haptic: "/output/haptic"));

            maps.Add(BuildStandardMap(
                "khrsimple", "OpenXR Simple Controller", "/interaction_profiles/khr/simple_controller", "Khronos", bothDevices,
                thumbstick: null,
                thumbClick: null,
                trigger: null,
                triggerBtn: "/input/select/click",
                grip: null,
                gripBtn: null,
                primaryLeft: null,
                primaryRight: null,
                secondaryLeft: null,
                secondaryRight: null,
                menuLeft: "/input/menu/click",
                gripPose: "/input/grip/pose",
                aimPose: "/input/aim/pose",
                palmPose: palmPath,
                haptic: "/output/haptic"));

            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(maps.Count);
                foreach (var map in maps)
                {
                    w.Write(map.name ?? "");
                    w.Write(map.localizedName ?? "");
                    w.Write(map.desiredInteractionProfile ?? "");
                    w.Write(map.manufacturer ?? "");
                    w.Write(map.serialNumber ?? "");

                    w.Write(map.deviceInfos?.Count ?? 0);
                    if (map.deviceInfos != null)
                    {
                        foreach (var d in map.deviceInfos)
                        {
                            w.Write((int)d.characteristics);
                            w.Write(d.userPath ?? "");
                        }
                    }

                    w.Write(map.actions.Count);
                    foreach (var act in map.actions)
                    {
                        w.Write(act.name ?? "");
                        w.Write(act.localizedName ?? "");
                        w.Write((int)act.type);

                        w.Write(act.usages?.Count ?? 0);
                        if (act.usages != null)
                        {
                            foreach (var u in act.usages)
                                w.Write(u ?? "");
                        }

                        w.Write(act.bindings?.Count ?? 0);
                        if (act.bindings != null)
                        {
                            foreach (var b in act.bindings)
                            {
                                w.Write(b.interactionProfileName ?? "");
                                w.Write(b.interactionPath ?? "");

                                if (b.userPaths != null)
                                {
                                    w.Write(b.userPaths.Count);
                                    foreach (var p in b.userPaths)
                                        w.Write(p ?? "");
                                }
                                else
                                {
                                    w.Write(map.deviceInfos?.Count ?? 0);
                                    if (map.deviceInfos != null)
                                    {
                                        foreach (var d in map.deviceInfos)
                                            w.Write(d.userPath ?? "");
                                    }
                                }
                            }
                        }
                    }
                }
                return ms.ToArray();
            }
        }

        private static ActionMapConfig BuildStandardMap(
            string name, string localizedName, string profile, string manufacturer, List<DeviceConfig> devices,
            string thumbstick, string thumbClick, string trigger, string triggerBtn,
            string grip, string gripBtn, string primaryLeft, string primaryRight,
            string secondaryLeft, string secondaryRight, string menuLeft,
            string gripPose, string aimPose, string palmPose, string haptic)
        {
            const string left = "/user/hand/left";
            const string right = "/user/hand/right";

            var actions = new List<ActionConfig>();

            void AddBoth(string aName, string aLoc, ActionType t, string usage, string path)
            {
                if (string.IsNullOrEmpty(path)) return;
                actions.Add(new ActionConfig
                {
                    name = aName,
                    localizedName = aLoc,
                    type = t,
                    usages = new List<string> { usage },
                    bindings = new List<ActionBinding>
                    {
                        new ActionBinding { interactionProfileName = profile, interactionPath = path }
                    }
                });
            }

            void AddSplit(string aName, string aLoc, ActionType t, string usage, string leftPath, string rightPath)
            {
                var bindings = new List<ActionBinding>();
                if (!string.IsNullOrEmpty(leftPath))
                    bindings.Add(new ActionBinding { interactionProfileName = profile, interactionPath = leftPath, userPaths = new List<string> { left } });
                if (!string.IsNullOrEmpty(rightPath))
                    bindings.Add(new ActionBinding { interactionProfileName = profile, interactionPath = rightPath, userPaths = new List<string> { right } });
                if (bindings.Count == 0) return;

                actions.Add(new ActionConfig
                {
                    name = aName,
                    localizedName = aLoc,
                    type = t,
                    usages = new List<string> { usage },
                    bindings = bindings
                });
            }

            AddBoth("thumbstick", "Thumbstick", ActionType.Axis2D, "Primary2DAxis", thumbstick);
            AddBoth("thumbstickClicked", "Thumbstick Clicked", ActionType.Binary, "Primary2DAxisClick", thumbClick);
            AddBoth("trigger", "Trigger", ActionType.Axis1D, "Trigger", trigger);
            AddBoth("triggerPressed", "Trigger Pressed", ActionType.Binary, "TriggerButton", triggerBtn);
            AddBoth("grip", "Grip", ActionType.Axis1D, "Grip", grip);
            AddBoth("gripPressed", "Grip Pressed", ActionType.Binary, "GripButton", gripBtn);
            AddSplit("primaryButton", "Primary Button", ActionType.Binary, "PrimaryButton", primaryLeft, primaryRight);
            AddSplit("secondaryButton", "Secondary Button", ActionType.Binary, "SecondaryButton", secondaryLeft, secondaryRight);
            AddSplit("menu", "Menu", ActionType.Binary, "MenuButton", menuLeft, null);
            AddBoth("devicePose", "Device Pose", ActionType.Pose, "Device", gripPose);
            AddBoth("pointer", "Pointer Pose", ActionType.Pose, "Pointer", aimPose);
            AddBoth("palmPose", "Palm Pose", ActionType.Pose, "Palm", palmPose);
            AddBoth("haptic", "Haptic Output", ActionType.Vibrate, "Haptic", haptic);

            return new ActionMapConfig
            {
                name = name,
                localizedName = localizedName,
                desiredInteractionProfile = profile,
                manufacturer = manufacturer,
                serialNumber = "",
                deviceInfos = devices,
                actions = actions
            };
        }

        public static bool InitializeAndStart(bool useMultiPass)
        {
            if (IsRunning) return true;

            try
            {
                string pluginsPath = Path.Combine(Application.dataPath, "Plugins", "x86_64");
                string loaderDll = Path.Combine(pluginsPath, "openxr_loader.dll");
                string unityOxrDll = Path.Combine(pluginsPath, "UnityOpenXR.dll");
                string manifestPath = Path.Combine(Application.dataPath, "UnitySubsystems", "UnityOpenXR", "UnitySubsystemsManifest.json");

                if (!File.Exists(unityOxrDll) || !File.Exists(loaderDll) || !File.Exists(manifestPath))
                {
                    Plugin.Log.LogError("Missing OpenXR native files in Iron Lung_Data/Plugins/x86_64 or UnitySubsystems/UnityOpenXR.");
                    return false;
                }

                _serializedActionMaps = BuildSerializedActionMaps(includePalmPose: false, includeTouchPro: false, includeTouchPlus: false);

                if (!Internal_LoadOpenXRLibrary("openxr_loader"))
                {
                    Plugin.Log.LogError("Failed to load openxr_loader.dll.");
                    return false;
                }

                IntPtr procAddr = Internal_GetProcAddressPtr(true);
                if (procAddr == IntPtr.Zero)
                {
                    Plugin.Log.LogError("NativeConfig_GetProcAddressPtr returned null.");
                    return false;
                }
                Internal_SetProcAddressPtrAndLoadStage1(procAddr);

                if (!Internal_InitializeSession())
                {
                    Plugin.Log.LogError("session_InitializeSession returned false.");
                    return false;
                }

                SetApplicationInfo();

                // i desperately hate palm pose. meta plz fix ur shit.
                Internal_RequestEnableExtensionString("XR_EXT_palm_pose");
                Internal_RequestEnableExtensionString("XR_FB_touch_controller_pro");
                Internal_RequestEnableExtensionString("XR_META_touch_controller_plus");

                if (!_callbacksRegistered)
                {
                    _nativeEventDelegate = OnNativeEvent;
                    Internal_SetCallbacks(_nativeEventDelegate);
                    _callbacksRegistered = true;
                }

                Internal_SetRenderMode(useMultiPass ? RenderMode.MultiPass : RenderMode.SinglePassInstanced);
                Internal_SetDepthSubmissionMode(DepthSubmissionMode.None);

                if (!CreateSubsystems())
                {
                    Plugin.Log.LogError("Failed to create OpenXR subsystems.");
                    return false;
                }

                Application.onBeforeRender += PumpMessageLoop;
                IsInitialized = true;
                _startRequested = true;

                if (!Internal_CreateSessionIfNeeded())
                {
                    Plugin.Log.LogWarning("Failed to create OpenXR session. No active VR headset/runtime found.");
                    return false;
                }

                for (int i = 0; i < 15 && !_started; i++)
                {
                    Internal_PumpMessageLoop();
                    if (_currentEvent == NativeEvent.XrReady || _currentEvent == NativeEvent.XrSynchronized ||
                        _currentEvent == NativeEvent.XrVisible || _currentEvent == NativeEvent.XrFocused)
                    {
                        StartSubsystemsInternal();
                        break;
                    }
                }

                if (IsRunning)
                {
                    ConfigureTrackingAndMirror();
                }

                return IsRunning;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"OpenXR init failed: {ex}");
                return false;
            }
        }

        private static bool CreateSubsystems()
        {
            var displayDescriptors = new List<XRDisplaySubsystemDescriptor>();
            SubsystemManager.GetSubsystemDescriptors(displayDescriptors);
            foreach (var desc in displayDescriptors)
            {
                if (desc.id == "OpenXR Display")
                {
                    DisplaySubsystem = desc.Create();
                    break;
                }
            }

            if (DisplaySubsystem == null)
            {
                Plugin.Log.LogError("Failed to create OpenXR Display subsystem.");
                return false;
            }

            var inputDescriptors = new List<XRInputSubsystemDescriptor>();
            SubsystemManager.GetSubsystemDescriptors(inputDescriptors);
            foreach (var desc in inputDescriptors)
            {
                if (desc.id == "OpenXR Input")
                {
                    InputSubsystem = desc.Create();
                    break;
                }
            }

            if (InputSubsystem == null)
            {
                Plugin.Log.LogError("Failed to create OpenXR Input subsystem.");
                return false;
            }

            return true;
        }

        private static void StartSubsystemsInternal()
        {
            if (_started || !_startRequested) return;

            Internal_BeginSession();

            if (DisplaySubsystem != null && !DisplaySubsystem.running)
                DisplaySubsystem.Start();

            if (DisplaySubsystem == null || !DisplaySubsystem.running)
            {
                return;
            }

            if (InputSubsystem != null && !InputSubsystem.running)
                InputSubsystem.Start();

            _started = true;
            IsRunning = true;
            ConfigureTrackingAndMirror();
        }

        private static void ConfigureTrackingAndMirror()
        {
            if (InputSubsystem != null)
            {
                var supported = InputSubsystem.GetSupportedTrackingOriginModes();
                if ((supported & TrackingOriginModeFlags.Floor) != 0)
                {
                    InputSubsystem.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor);
                }
                else if ((supported & TrackingOriginModeFlags.Device) != 0)
                {
                    InputSubsystem.TrySetTrackingOriginMode(TrackingOriginModeFlags.Device);
                }
            }

            if (DisplaySubsystem != null)
            {
                bool useRecCam = Plugin.RecordingCamera.Value;
                DisplaySubsystem.SetPreferredMirrorBlitMode(useRecCam ? XRMirrorViewBlitMode.None : XRMirrorViewBlitMode.LeftEye);
            }
        }

        private static void SetApplicationInfo()
        {
            uint appHash = HashString(Application.version ?? "1.0");
            uint engHash = HashString(Application.unityVersion ?? "2021.1.15f1");
            Internal_SetApplicationInfo("Iron Lung: SIMON", appHash, engHash);
        }

        private static uint HashString(string s)
        {
            using (var md5 = MD5.Create())
            {
                byte[] data = md5.ComputeHash(Encoding.UTF8.GetBytes(s));
                if (BitConverter.IsLittleEndian) Array.Reverse(data);
                return BitConverter.ToUInt32(data, 0);
            }
        }

        private static void OnNativeEvent(NativeEvent e, ulong payload)
        {
            _currentEvent = e;

            switch (e)
            {
                case NativeEvent.XrInstanceChanged:
                    if (Internal_GetRuntimeName(out IntPtr rtPtr) && rtPtr != IntPtr.Zero)
                        RuntimeName = Marshal.PtrToStringAnsi(rtPtr) ?? "";
                    IsPalmPoseEnabled = Internal_IsExtensionEnabled("XR_EXT_palm_pose");
                    IsTouchProEnabled = Internal_IsExtensionEnabled("XR_FB_touch_controller_pro");
                    IsTouchPlusEnabled = Internal_IsExtensionEnabled("XR_META_touch_controller_plus");
                    Plugin.Log.LogInfo($"OpenXR runtime: {RuntimeName}");

                    _serializedActionMaps = BuildSerializedActionMaps(
                        includePalmPose: IsPalmPoseEnabled,
                        includeTouchPro: IsTouchProEnabled,
                        includeTouchPlus: IsTouchPlusEnabled);

                    Input_InstanceHasChanged();
                    if (_serializedActionMaps != null && _serializedActionMaps.Length > 0)
                    {
                        Input_SendActionDataToProvider(_serializedActionMaps, (uint)_serializedActionMaps.Length);
                    }
                    break;

                case NativeEvent.XrSessionChanged:
                    Input_CreateActionsAndSuggestedBindings();
                    Input_AttachActionSetsToSession();
                    break;

                case NativeEvent.XrReady:
                    StartSubsystemsInternal();
                    break;

                case NativeEvent.XrStopping:
                    if (InputSubsystem != null && InputSubsystem.running) InputSubsystem.Stop();
                    if (DisplaySubsystem != null && DisplaySubsystem.running) DisplaySubsystem.Stop();
                    Internal_EndSession();
                    _started = false;
                    IsRunning = false;
                    break;
            }
        }

        private static void PumpMessageLoop()
        {
            if (!IsInitialized) return;
            if (_currentEvent == NativeEvent.XrIdle || _currentEvent == NativeEvent.XrStopping || _currentEvent == NativeEvent.XrExiting)
            {
                double now = Time.realtimeSinceStartup;
                if (now - _lastPollTime < 0.1) return;
                _lastPollTime = now;
            }
            Internal_PumpMessageLoop();
        }

        public static void Tick()
        {
            if (IsInitialized && !_started && _startRequested)
            {
                Internal_PumpMessageLoop();
                if (_currentEvent == NativeEvent.XrReady)
                {
                    StartSubsystemsInternal();
                    if (IsRunning)
                    {
                        var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                        VRRig.SetupForScene(activeScene.name);
                        UI.VRUIManager.SetupForScene(activeScene.name);
                    }
                }
            }
        }

        public static void Shutdown()
        {
            if (!IsInitialized) return;
            try
            {
                Application.onBeforeRender -= PumpMessageLoop;

                if (InputSubsystem != null)
                {
                    if (InputSubsystem.running) InputSubsystem.Stop();
                    InputSubsystem.Destroy();
                    InputSubsystem = null;
                }

                if (DisplaySubsystem != null)
                {
                    if (DisplaySubsystem.running) DisplaySubsystem.Stop();
                    DisplaySubsystem.Destroy();
                    DisplaySubsystem = null;
                }

                Internal_EndSession();
                Internal_DestroySession();
                Internal_UnloadOpenXRLibrary();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Exception during OpenXR shutdown: {ex.Message}");
            }
            finally
            {
                IsInitialized = false;
                IsRunning = false;
                _started = false;
                _startRequested = false;
            }
        }
    }
}
