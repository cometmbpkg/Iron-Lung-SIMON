using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using IronLungVR.UI;
using IronLungVR.VR;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace IronLungVR
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.ironlung.simon";
        public const string PluginName = "Iron Lung: SIMON";
        public const string PluginVersion = "1.0.0";

        public static Plugin Instance { get; private set; }
        public static ManualLogSource Log { get; private set; }

        public static ConfigEntry<bool> EnableVR;
        public static ConfigEntry<bool> UseMultiPass;
        public static ConfigEntry<bool> UseSimonAvatar;
        public static ConfigEntry<bool> SnapTurn;
        public static ConfigEntry<float> SnapTurnAngle;
        public static ConfigEntry<float> SmoothTurnSpeed;
        public static ConfigEntry<bool> HandOrientedMovement;
        public static ConfigEntry<bool> SeatedMode;
        public static ConfigEntry<float> HeightOffset;
        public static ConfigEntry<float> HapticIntensity;
        public static ConfigEntry<float> ShakeIntensity;
        public static ConfigEntry<bool> HeadClipProtection;
        public static ConfigEntry<bool> RecordingCamera;
        public static ConfigEntry<bool> PhysicalButtonPress;
        public static ConfigEntry<bool> ToggleGrip;
        public static ConfigEntry<float> RemoteInteractRange;
        public static ConfigEntry<float> PlayerColliderRadius;
        public static ConfigEntry<float> CalibratedHeight;
        public static ConfigEntry<float> CalibratedArmScale;
        public static ConfigEntry<bool> PreferPalmPose;
        public static ConfigEntry<float> HandPosOffsetX;
        public static ConfigEntry<float> HandPosOffsetY;
        public static ConfigEntry<float> HandPosOffsetZ;
        public static ConfigEntry<float> HandRotOffsetX;
        public static ConfigEntry<float> HandRotOffsetY;
        public static ConfigEntry<float> HandRotOffsetZ;

        private Harmony _harmony;
        private GameObject _vrManagerObj;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            BindConfig();

            if (!EnableVR.Value)
            {
                Log.LogInfo("SIMON is disabled in config.");
                return;
            }

            Log.LogInfo($"Initializing {PluginName} v{PluginVersion}...");

            _harmony = new Harmony(PluginGuid);
            _harmony.PatchAll();

            _vrManagerObj = new GameObject("IronLungVR_Manager");
            DontDestroyOnLoad(_vrManagerObj);
            _vrManagerObj.hideFlags = HideFlags.HideAndDontSave;
            _vrManagerObj.AddComponent<VRManagerHost>();

            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void BindConfig()
        {
            EnableVR = Config.Bind("General", "EnableVR", true, "enable VR");
            UseSimonAvatar = Config.Bind("General", "UseSimonAvatar", true, "show Simon body instead of controllers");
            UseMultiPass = Config.Bind("Rendering", "UseMultiPass", true, "use multipass stereo rendering");
            RecordingCamera = Config.Bind("Rendering", "RecordingCamera", false, "wide FOV desktop recording cam");

            SnapTurn = Config.Bind("Locomotion", "SnapTurn", true, "snap turn (false = smooth)");
            SnapTurnAngle = Config.Bind("Locomotion", "SnapTurnAngle", 30f, "degrees per snap turn");
            SmoothTurnSpeed = Config.Bind("Locomotion", "SmoothTurnSpeed", 90f, "smooth turn deg/s");
            HandOrientedMovement = Config.Bind("Locomotion", "HandOrientedMovement", false, "move along left hand instead of head");
            PlayerColliderRadius = Config.Bind("Locomotion", "PlayerColliderRadius", 0.07f, "player collider radius");

            SeatedMode = Config.Bind("Comfort", "SeatedMode", false, "seated eye height offset");
            HeightOffset = Config.Bind("Comfort", "HeightOffset", 0.0f, "vertical height offset");
            HapticIntensity = Config.Bind("Comfort", "HapticIntensity", 1.0f, "haptics multiplier (0-2)");
            ShakeIntensity = Config.Bind("Comfort", "ShakeIntensity", 0.35f, "impact shake scale (0-1)");
            HeadClipProtection = Config.Bind("Comfort", "HeadClipProtection", true, "fade to black in walls");

            PhysicalButtonPress = Config.Bind("Controls", "PhysicalButtonPress", true, "touch buttons directly");
            ToggleGrip = Config.Bind("Controls", "ToggleGrip", false, "toggle grip instead of hold");
            RemoteInteractRange = Config.Bind("Controls", "RemoteInteractRange", 0.9f, "remote grab/use range");
            CalibratedHeight = Config.Bind("Comfort", "CalibratedHeight", 0.0f, "calibrated eye height (0 = auto)");
            CalibratedArmScale = Config.Bind("Comfort", "CalibratedArmScale", 1.0f, "calibrated arm scale");

            PreferPalmPose = Config.Bind("ControllerCalibration", "PreferPalmPose", true, "use OpenXR palm pose if supported");
            HandPosOffsetX = Config.Bind("ControllerCalibration", "HandPosOffsetX", 0f, "hand offset X");
            HandPosOffsetY = Config.Bind("ControllerCalibration", "HandPosOffsetY", 0f, "hand offset Y");
            HandPosOffsetZ = Config.Bind("ControllerCalibration", "HandPosOffsetZ", 0f, "hand offset Z");
            HandRotOffsetX = Config.Bind("ControllerCalibration", "HandRotOffsetX", 0f, "hand pitch offset");
            HandRotOffsetY = Config.Bind("ControllerCalibration", "HandRotOffsetY", 0f, "hand yaw offset");
            HandRotOffsetZ = Config.Bind("ControllerCalibration", "HandRotOffsetZ", 0f, "hand roll offset");
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (OpenXRBootstrap.IsRunning)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
            }

            VRRig.SetupForScene(scene.name);
            VRUIManager.SetupForScene(scene.name);
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            OpenXRBootstrap.Shutdown();
        }
    }

    [DefaultExecutionOrder(-31000)]
    internal class VRManagerHost : MonoBehaviour
    {
        private bool _initAttempted;

        private void Start()
        {
            TryStartOpenXR();
        }

        private void TryStartOpenXR()
        {
            if (_initAttempted) return;
            _initAttempted = true;

            bool ok = OpenXRBootstrap.InitializeAndStart(Plugin.UseMultiPass.Value);
            if (ok)
            {
                Plugin.Log.LogInfo("OpenXR started.");
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;

                var activeScene = SceneManager.GetActiveScene();
                VRRig.SetupForScene(activeScene.name);
                VRUIManager.SetupForScene(activeScene.name);
            }
            else
            {
                Plugin.Log.LogWarning("OpenXR failed to start. Make sure your VR runtime is running.");
            }
        }

        private void Update()
        {
            OpenXRBootstrap.Tick();
            VRInput.Update();
        }

        private void OnApplicationQuit()
        {
            OpenXRBootstrap.Shutdown();
        }
    }
}
