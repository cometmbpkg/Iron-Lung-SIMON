using HarmonyLib;
using IronLungVR.Interactions;
using IronLungVR.UI;
using IronLungVR.VR;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace IronLungVR.Patches
{
    [HarmonyPatch(typeof(MyMouseLook))]
    internal static class MyMouseLookPatches
    {
        [HarmonyPatch("Start")]
        [HarmonyPostfix]
        private static void StartPostfix(MyMouseLook __instance)
        {
            if (!OpenXRBootstrap.IsRunning) return;
            __instance.lockcursor = false;
        }

        [HarmonyPatch("RotateBasedOnInput")]
        [HarmonyPrefix]
        private static bool RotatePrefix()
        {
            return !OpenXRBootstrap.IsRunning;
        }

        [HarmonyPatch("DoCursorLock")]
        [HarmonyPrefix]
        private static bool DoCursorLockPrefix()
        {
            if (!OpenXRBootstrap.IsRunning) return true;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
            return false;
        }
    }

    [HarmonyPatch(typeof(MyCharacterControllerScript))]
    internal static class CharacterControllerPatches
    {
        [HarmonyPatch("MovementKeys")]
        [HarmonyPrefix]
        private static bool MovementKeysPrefix()
        {
            return !OpenXRBootstrap.IsRunning;
        }
    }

    [HarmonyPatch(typeof(InteractScript))]
    internal static class InteractScriptPatches
    {
        [HarmonyPatch("Update")]
        [HarmonyPrefix]
        private static bool UpdatePrefix(InteractScript __instance)
        {
            if (!OpenXRBootstrap.IsRunning) return true;

            if (VRInput.Left.MenuButtonDown || VRInput.Left.PrimaryButtonDown || Input.GetKeyDown(KeyCode.Escape))
            {
                if (VRSettingsMenu.Instance != null)
                {
                    if (__instance.ExitPrompt != null) __instance.ExitPrompt.alpha = 0f;
                    VRSettingsMenu.Instance.Toggle();
                    return false;
                }

                bool show = __instance.ExitPrompt != null && __instance.ExitPrompt.alpha < 0.5f;
                if (__instance.ExitPrompt != null)
                    __instance.ExitPrompt.alpha = show ? 1f : 0f;
                return false;
            }

            if (VRSettingsMenu.IsOpen)
            {
                return false;
            }

            if (__instance.ExitPrompt != null && __instance.ExitPrompt.alpha >= 0.99f)
            {
                if (VRInput.Right.PrimaryButtonDown)
                {
                    SceneManager.LoadScene("Menu");
                    return false;
                }
                if (VRInput.Right.SecondaryButtonDown)
                {
                    __instance.ExitPrompt.alpha = 0f;
                    return false;
                }
                return false;
            }

            return false;
        }

        [HarmonyPatch("FixedUpdate")]
        [HarmonyPrefix]
        private static bool FixedUpdatePrefix(InteractScript __instance)
        {
            if (!OpenXRBootstrap.IsRunning) return true;

            if (__instance.Cursor != null)
            {
                __instance.Cursor.alpha = 0f;
            }

            bool extInWorld = VRFireExtinguisher.Instance != null && VRFireExtinguisher.Instance.IsInWorld;
            if (__instance.Extinguisher != null && !__instance.HasExtinguisher && !extInWorld && __instance.Extinguisher.activeSelf)
            {
                __instance.Extinguisher.SetActive(false);
            }

            return false;
        }
    }

    [HarmonyPatch(typeof(TerminalScript), "Update")]
    internal static class TerminalScriptVRPatch
    {
        [HarmonyPrefix]
        private static bool UpdatePrefix()
        {
            return !OpenXRBootstrap.IsRunning;
        }
    }

    [HarmonyPatch(typeof(MonsterModelTriggerScript), "Update")]
    internal static class MonsterTriggerVRPatch
    {
        [HarmonyPostfix]
        private static void UpdatePostfix(MonsterModelTriggerScript __instance)
        {
            if (!OpenXRBootstrap.IsRunning || !__instance.DoActivate || __instance.DoingAttackDelay) return;

            var rig = VRRig.Instance;
            if (rig == null || rig.MainCamera == null) return;

            float headYaw = rig.MainCamera.transform.eulerAngles.y;
            if (headYaw > 240f && headYaw < 300f)
            {
                __instance.DoingAttackDelay = true;
            }
        }
    }

    [HarmonyPatch(typeof(PersistScript), "ApplySettings")]
    internal static class PersistSettingsVRPatch
    {
        [HarmonyPostfix]
        private static void ApplySettingsPostfix()
        {
            if (!OpenXRBootstrap.IsRunning) return;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
        }
    }

    [HarmonyPatch(typeof(IntroManager), "Update")]
    internal static class IntroManagerVRPatch
    {
        [HarmonyPostfix]
        private static void UpdatePostfix(IntroManager __instance)
        {
            if (!OpenXRBootstrap.IsRunning) return;
            if (__instance.TimeUntilSceneChange <= 0f)
            {
                if (VRInput.Left.TriggerDown || VRInput.Right.TriggerDown ||
                    VRInput.Left.PrimaryButtonDown || VRInput.Right.PrimaryButtonDown)
                {
                    VRInput.SendHapticBoth(0.3f, 0.05f);
                    SceneManager.LoadScene("MainScene");
                }
            }
        }
    }

    [HarmonyPatch(typeof(MainComputerController))]
    internal static class MainComputerHapticsVRPatch
    {
        private static readonly AccessTools.FieldRef<MainComputerController, bool> TakingPictureRef =
            AccessTools.FieldRefAccess<MainComputerController, bool>("TakingPicture");

        [HarmonyPatch("TakePicture")]
        [HarmonyPrefix]
        private static void TakePicturePrefix(MainComputerController __instance, out bool __state)
        {
            __state = !TakingPictureRef(__instance);
        }

        [HarmonyPatch("TakePicture")]
        [HarmonyPostfix]
        private static void TakePicturePostfix(bool __state)
        {
            if (!OpenXRBootstrap.IsRunning || !__state) return;
            VRSubmarineHaptics.Instance?.OnCameraShutterStarted();
            VRSubmarineEnv.Instance?.OnCameraShutterStarted();
        }

        [HarmonyPatch("PictureDone")]
        [HarmonyPostfix]
        private static void PictureDonePostfix()
        {
            if (!OpenXRBootstrap.IsRunning) return;
            VRSubmarineHaptics.Instance?.OnCameraPictureDeveloped();
            VRSubmarineEnv.Instance?.OnCameraPictureDeveloped();
        }

        [HarmonyPatch("ResetScreen")]
        [HarmonyPostfix]
        private static void ResetScreenPostfix()
        {
            if (!OpenXRBootstrap.IsRunning) return;
            VRSubmarineEnv.Instance?.OnCameraScreenReset();
        }
    }

    [HarmonyPatch(typeof(BlinkerScript), "UpdateBlinkState")]
    internal static class ProximityBlinkerHapticsVRPatch
    {
        [HarmonyPostfix]
        private static void UpdateBlinkStatePostfix(BlinkerScript __instance, bool b)
        {
            if (!OpenXRBootstrap.IsRunning || !b) return;
            VRSubmarineHaptics.Instance?.OnProximityBlink(__instance);
        }
    }

    [HarmonyPatch(typeof(SubController))]
    internal static class SubControllerHapticsVRPatch
    {
        [HarmonyPatch("SetMonsterAttack")]
        [HarmonyPostfix]
        private static void SetMonsterAttackPostfix()
        {
            if (!OpenXRBootstrap.IsRunning) return;
            VRSubmarineHaptics.Instance?.OnMonsterAttackWarning();
        }

        [HarmonyPatch("DoMonsterAttack")]
        [HarmonyPostfix]
        private static void DoMonsterAttackPostfix()
        {
            if (!OpenXRBootstrap.IsRunning) return;
            VRSubmarineHaptics.Instance?.OnMonsterImpact();
        }

        [HarmonyPatch("DoDeath")]
        [HarmonyPostfix]
        private static void DoDeathPostfix()
        {
            if (!OpenXRBootstrap.IsRunning) return;
            VRSubmarineHaptics.Instance?.OnSubDeath();
        }
    }
}
