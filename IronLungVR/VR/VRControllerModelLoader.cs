using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Rendering;

namespace IronLungVR.VR
{
    public static class VRControllerModelLoader
    {
        private class CachedControllerModel
        {
            public string ModelName;
            public Mesh Mesh;
            public Texture2D DiffuseTex;
            public Material MenuMaterial;
            public Material MainSceneMaterial;
            public Vector3 ModelPosInGrip;
            public Quaternion ModelRotInGrip;

            public Material GetMaterial(bool isMainScene)
            {
                if (isMainScene)
                {
                    if (MainSceneMaterial == null) MainSceneMaterial = CreateControllerMaterial(DiffuseTex, true);
                    return MainSceneMaterial;
                }
                if (MenuMaterial == null) MenuMaterial = CreateControllerMaterial(DiffuseTex, false);
                return MenuMaterial;
            }
        }

        private static readonly Dictionary<string, CachedControllerModel> _cache = new Dictionary<string, CachedControllerModel>(StringComparer.OrdinalIgnoreCase);
        private static List<string> _renderModelRoots;
        private static string _steamVRLogDir;
        private static string _detectedSteamVRHmdModel;
        private static bool _checkedSteamVRPaths;

        public static GameObject CreateControllerVisual(VRHandSide side, bool isMainScene, out bool isNativeModel)
        {
            isNativeModel = false;
            FindSteamVRPaths();

            string modelName = ResolveBestModelName(side);
            if (!string.IsNullOrEmpty(modelName))
            {
                var cached = LoadOrGetCachedModel(modelName);
                if (cached != null && cached.Mesh != null)
                {
                    var root = new GameObject($"VRController_{side}_{cached.ModelName}");
                    var meshGo = new GameObject("ControllerMesh");
                    meshGo.transform.SetParent(root.transform, false);
                    meshGo.transform.localPosition = cached.ModelPosInGrip;
                    meshGo.transform.localRotation = cached.ModelRotInGrip;
                    meshGo.transform.localScale = Vector3.one;

                    var mf = meshGo.AddComponent<MeshFilter>();
                    mf.sharedMesh = cached.Mesh;

                    var mr = meshGo.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = cached.GetMaterial(isMainScene);
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;

                    isNativeModel = true;
                    return root;
                }
            }

            return CreateBoxHandFallback(side);
        }

        private static Material CreateControllerMaterial(Texture2D diffuseTex, bool isMainScene)
        {
            Shader shader = Shader.Find("Standard") ?? Shader.Find("Unlit/Texture") ?? Shader.Find("Unlit/Color");
            var mat = new Material(shader);
            mat.color = Color.white;
            if (diffuseTex != null)
            {
                mat.mainTexture = diffuseTex;
            }
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.35f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.12f);

            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                if (diffuseTex != null && mat.HasProperty("_EmissionMap"))
                    mat.SetTexture("_EmissionMap", diffuseTex);
                float emit = isMainScene ? 0.08f : 0.22f;
                mat.SetColor("_EmissionColor", new Color(emit, emit, emit * 1.05f, 1f));
            }
            return mat;
        }

        private static string ResolveBestModelName(VRHandSide side)
        {
            string handSuffix = side == VRHandSide.Left ? "left" : "right";
            string userPath = side == VRHandSide.Left ? "/user/hand/left" : "/user/hand/right";
            string oxrProfile = OpenXRBootstrap.GetCurrentInteractionProfile(userPath) ?? "";
            var hand = VRInput.GetHand(side);
            string steamHmd = GetLatestSteamVRHmdModel() ?? "";

            string combined = $"{oxrProfile} {hand.DeviceName} {hand.Manufacturer} {steamHmd}".ToLowerInvariant();

            var candidates = new List<string>();

            if (combined.Contains("touch_controller_pro") || combined.Contains("quest pro") || combined.Contains("questpro") || combined.Contains("seacliff"))
            {
                candidates.Add($"oculus_quest_pro_controller_{handSuffix}");
            }
            if (combined.Contains("touch_controller_plus") || combined.Contains("quest 3") || combined.Contains("quest3") || combined.Contains("eureka"))
            {
                candidates.Add($"oculus_quest_plus_controller_{handSuffix}");
            }
            if (combined.Contains("quest 2") || combined.Contains("quest2") || combined.Contains("hollywood"))
            {
                candidates.Add($"oculus_quest2_controller_{handSuffix}");
            }
            if (combined.Contains("rift s") || combined.Contains("rifts"))
            {
                candidates.Add($"oculus_rifts_controller_{handSuffix}");
            }
            if (combined.Contains("cv1") || combined.Contains("rift cv1"))
            {
                candidates.Add($"oculus_cv1_controller_{handSuffix}");
            }
            if (combined.Contains("index") || combined.Contains("knuckles") || combined.Contains("valve"))
            {
                candidates.Add($"valve_controller_knu_1_0_{handSuffix}");
            }
            if (combined.Contains("pico") && combined.Contains("ultra"))
            {
                candidates.Add($"pico_4_ultra_controller_{handSuffix}");
            }
            if (combined.Contains("pico"))
            {
                candidates.Add($"pico_4_controller_{handSuffix}");
            }
            if (combined.Contains("focus3") || combined.Contains("focus 3"))
            {
                candidates.Add($"vive_focus3_controller_{handSuffix}");
            }
            if (combined.Contains("vive"))
            {
                candidates.Add("vr_controller_vive_1_5");
            }
            if (combined.Contains("oculus") || combined.Contains("meta") || combined.Contains("quest") || combined.Contains("touch"))
            {
                candidates.Add($"oculus_quest_plus_controller_{handSuffix}");
                candidates.Add($"oculus_quest2_controller_{handSuffix}");
                candidates.Add($"oculus_quest_controller_{handSuffix}");
                candidates.Add($"oculus_cv1_controller_{handSuffix}");
            }

            foreach (var c in candidates)
            {
                if (FindRenderModelDirectory(c) != null)
                    return c;
            }

            return null;
        }

        private static void FindSteamVRPaths()
        {
            if (_checkedSteamVRPaths) return;
            _checkedSteamVRPaths = true;
            _renderModelRoots = new List<string>();

            var runtimeDirs = new List<string>();
            try
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string vrPathFile = Path.Combine(localAppData, "openvr", "openvrpaths.vrpath");
                if (File.Exists(vrPathFile))
                {
                    string json = File.ReadAllText(vrPathFile);
                    foreach (string dir in ExtractJsonStringArray(json, "runtime"))
                        if (Directory.Exists(dir)) runtimeDirs.Add(dir);
                    foreach (string dir in ExtractJsonStringArray(json, "external_drivers"))
                        if (Directory.Exists(dir)) runtimeDirs.Add(dir);
                    foreach (string dir in ExtractJsonStringArray(json, "log"))
                        if (Directory.Exists(dir)) { _steamVRLogDir = dir; break; }
                }
            }
            catch
            {
            }

            string[] defaultPaths =
            {
                @"C:\Program Files (x86)\Steam\steamapps\common\SteamVR",
                @"C:\Program Files\Steam\steamapps\common\SteamVR",
                @"D:\SteamLibrary\steamapps\common\SteamVR"
            };
            foreach (string dp in defaultPaths)
            {
                if (Directory.Exists(dp) && !runtimeDirs.Contains(dp))
                    runtimeDirs.Add(dp);
            }

            foreach (string root in runtimeDirs)
            {
                AddIfExists(Path.Combine(root, "resources", "rendermodels"));
                string driversDir = Path.Combine(root, "drivers");
                if (Directory.Exists(driversDir))
                {
                    try
                    {
                        foreach (string driver in Directory.GetDirectories(driversDir))
                        {
                            AddIfExists(Path.Combine(driver, "resources", "rendermodels"));
                        }
                    }
                    catch { }
                }
            }
        }

        private static void AddIfExists(string path)
        {
            if (Directory.Exists(path) && !_renderModelRoots.Contains(path))
            {
                _renderModelRoots.Add(path);
            }
        }

        private static string GetLatestSteamVRHmdModel()
        {
            if (_detectedSteamVRHmdModel != null) return _detectedSteamVRHmdModel;
            _detectedSteamVRHmdModel = "";

            if (string.IsNullOrEmpty(_steamVRLogDir)) return _detectedSteamVRHmdModel;
            string logPath = Path.Combine(_steamVRLogDir, "vrserver.txt");
            if (!File.Exists(logPath)) return _detectedSteamVRHmdModel;

            try
            {
                using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long readLen = Math.Min(fs.Length, 48 * 1024);
                    fs.Seek(-readLen, SeekOrigin.End);
                    byte[] buf = new byte[readLen];
                    int n = fs.Read(buf, 0, buf.Length);
                    string tail = System.Text.Encoding.UTF8.GetString(buf, 0, n);

                    var matches = Regex.Matches(tail, @"ModelNumber\s+([^\r\n]+)");
                    if (matches.Count > 0)
                    {
                        _detectedSteamVRHmdModel = matches[matches.Count - 1].Groups[1].Value.Trim();
                    }
                }
            }
            catch
            {
            }

            return _detectedSteamVRHmdModel;
        }

        private static string FindRenderModelDirectory(string modelName)
        {
            if (_renderModelRoots == null || string.IsNullOrEmpty(modelName)) return null;
            foreach (string root in _renderModelRoots)
            {
                string candidate = Path.Combine(root, modelName);
                if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, modelName + ".obj")))
                {
                    return candidate;
                }
            }
            return null;
        }

        private static CachedControllerModel LoadOrGetCachedModel(string modelName)
        {
            if (_cache.TryGetValue(modelName, out var existing))
                return existing;

            string dir = FindRenderModelDirectory(modelName);
            if (dir == null) return null;

            string objPath = Path.Combine(dir, modelName + ".obj");
            string mtlPath = Path.Combine(dir, modelName + ".mtl");
            string jsonPath = Path.Combine(dir, modelName + ".json");

            try
            {
                Mesh mesh = ParseWavefrontObj(objPath, modelName);
                if (mesh == null) return null;

                Texture2D diffTex = LoadDiffuseTextureFromMtl(dir, mtlPath, modelName);
                ParseGripTransformFromJson(jsonPath, out Vector3 modelPosInGrip, out Quaternion modelRotInGrip);

                var cached = new CachedControllerModel
                {
                    ModelName = modelName,
                    Mesh = mesh,
                    DiffuseTex = diffTex,
                    ModelPosInGrip = modelPosInGrip,
                    ModelRotInGrip = modelRotInGrip
                };
                _cache[modelName] = cached;
                return cached;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Failed to load controller model '{modelName}': {ex.Message}");
                return null;
            }
        }

        private static Mesh ParseWavefrontObj(string objPath, string meshName)
        {
            var rawVerts = new List<Vector3>(8192);
            var rawUVs = new List<Vector2>(8192);
            var rawNorms = new List<Vector3>(8192);

            var outVerts = new List<Vector3>(16384);
            var outUVs = new List<Vector2>(16384);
            var outNorms = new List<Vector3>(16384);
            var outTris = new List<int>(24576);
            var vertCache = new Dictionary<long, int>(16384);

            var inv = CultureInfo.InvariantCulture;
            var faceIndices = new List<int>(8);

            using (var sr = new StreamReader(objPath))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (line.Length < 2) continue;
                    char c0 = line[0];
                    char c1 = line[1];

                    if (c0 == 'v' && c1 == ' ')
                    {
                        var parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 4 &&
                            float.TryParse(parts[1], NumberStyles.Float, inv, out float x) &&
                            float.TryParse(parts[2], NumberStyles.Float, inv, out float y) &&
                            float.TryParse(parts[3], NumberStyles.Float, inv, out float z))
                        {
                            rawVerts.Add(new Vector3(x, y, -z));
                        }
                    }
                    else if (c0 == 'v' && c1 == 't' && line.Length > 2 && line[2] == ' ')
                    {
                        var parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 3 &&
                            float.TryParse(parts[1], NumberStyles.Float, inv, out float u) &&
                            float.TryParse(parts[2], NumberStyles.Float, inv, out float v))
                        {
                            rawUVs.Add(new Vector2(u, v));
                        }
                    }
                    else if (c0 == 'v' && c1 == 'n' && line.Length > 2 && line[2] == ' ')
                    {
                        var parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 4 &&
                            float.TryParse(parts[1], NumberStyles.Float, inv, out float nx) &&
                            float.TryParse(parts[2], NumberStyles.Float, inv, out float ny) &&
                            float.TryParse(parts[3], NumberStyles.Float, inv, out float nz))
                        {
                            rawNorms.Add(new Vector3(nx, ny, -nz));
                        }
                    }
                    else if (c0 == 'f' && c1 == ' ')
                    {
                        var parts = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length < 4) continue;

                        faceIndices.Clear();
                        for (int i = 1; i < parts.Length; i++)
                        {
                            int vi = 0, ti = 0, ni = 0;
                            string tok = parts[i];
                            int s1 = tok.IndexOf('/');
                            if (s1 < 0)
                            {
                                int.TryParse(tok, out vi);
                            }
                            else
                            {
                                int.TryParse(tok.Substring(0, s1), out vi);
                                int s2 = tok.IndexOf('/', s1 + 1);
                                if (s2 < 0)
                                {
                                    int.TryParse(tok.Substring(s1 + 1), out ti);
                                }
                                else
                                {
                                    if (s2 > s1 + 1) int.TryParse(tok.Substring(s1 + 1, s2 - s1 - 1), out ti);
                                    if (s2 + 1 < tok.Length) int.TryParse(tok.Substring(s2 + 1), out ni);
                                }
                            }

                            int vIdx = vi > 0 ? vi - 1 : (vi < 0 ? rawVerts.Count + vi : -1);
                            int tIdx = ti > 0 ? ti - 1 : (ti < 0 ? rawUVs.Count + ti : -1);
                            int nIdx = ni > 0 ? ni - 1 : (ni < 0 ? rawNorms.Count + ni : -1);
                            if (vIdx < 0 || vIdx >= rawVerts.Count) continue;

                            long key = ((long)(vIdx + 1) << 40) | ((long)(tIdx + 1) << 20) | (uint)(nIdx + 1);
                            if (!vertCache.TryGetValue(key, out int finalIdx))
                            {
                                finalIdx = outVerts.Count;
                                vertCache[key] = finalIdx;
                                outVerts.Add(rawVerts[vIdx]);
                                outUVs.Add(tIdx >= 0 && tIdx < rawUVs.Count ? rawUVs[tIdx] : Vector2.zero);
                                outNorms.Add(nIdx >= 0 && nIdx < rawNorms.Count ? rawNorms[nIdx] : Vector3.up);
                            }
                            faceIndices.Add(finalIdx);
                        }

                        for (int k = 1; k + 1 < faceIndices.Count; k++)
                        {
                            outTris.Add(faceIndices[0]);
                            outTris.Add(faceIndices[k + 1]);
                            outTris.Add(faceIndices[k]);
                        }
                    }
                }
            }

            if (outVerts.Count == 0 || outTris.Count == 0) return null;

            var mesh = new Mesh { name = meshName };
            if (outVerts.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(outVerts);
            mesh.SetUVs(0, outUVs);
            if (rawNorms.Count > 0)
                mesh.SetNormals(outNorms);
            else
                mesh.RecalculateNormals();
            mesh.SetTriangles(outTris, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false);

            return mesh;
        }

        private static Texture2D LoadDiffuseTextureFromMtl(string dir, string mtlPath, string modelName)
        {
            string texPath = null;
            if (File.Exists(mtlPath))
            {
                foreach (string rawLine in File.ReadAllLines(mtlPath))
                {
                    string line = rawLine.Trim();
                    if (line.StartsWith("map_Kd", StringComparison.OrdinalIgnoreCase))
                    {
                        string rel = line.Substring(6).Trim();
                        string full = Path.Combine(dir, rel);
                        if (File.Exists(full))
                        {
                            texPath = full;
                            break;
                        }
                    }
                }
            }

            if (texPath == null)
            {
                string[] fallbacks =
                {
                    modelName + "_color.png",
                    modelName + "_diff.png",
                    modelName + ".png",
                    "onepointfive_texture.png"
                };
                foreach (string fb in fallbacks)
                {
                    string full = Path.Combine(dir, fb);
                    if (File.Exists(full)) { texPath = full; break; }
                }
            }

            if (texPath == null) return null;

            byte[] pngBytes = File.ReadAllBytes(texPath);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            if (tex.LoadImage(pngBytes))
            {
                tex.name = Path.GetFileNameWithoutExtension(texPath);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.anisoLevel = 4;
                return tex;
            }
            UnityEngine.Object.Destroy(tex);
            return null;
        }

        private static void ParseGripTransformFromJson(string jsonPath, out Vector3 modelPosInGrip, out Quaternion modelRotInGrip)
        {
            modelPosInGrip = Vector3.zero;
            modelRotInGrip = Quaternion.identity;

            if (!File.Exists(jsonPath)) return;
            string json = File.ReadAllText(jsonPath);

            string[] keys = { "openxr_grip", "handgrip", "grip" };
            foreach (string key in keys)
            {
                if (TryExtractComponentLocal(json, key, out Vector3 originRh, out Vector3 rotRhDeg))
                {
                    Vector3 gripPosInModel = new Vector3(originRh.x, originRh.y, -originRh.z);

                    Quaternion gripRotInModel =
                        Quaternion.AngleAxis(rotRhDeg.z, Vector3.forward) *
                        Quaternion.AngleAxis(-rotRhDeg.y, Vector3.up) *
                        Quaternion.AngleAxis(-rotRhDeg.x, Vector3.right);

                    modelRotInGrip = Quaternion.Inverse(gripRotInModel);
                    modelPosInGrip = -(modelRotInGrip * gripPosInModel);
                    return;
                }
            }
        }

        private static bool TryExtractComponentLocal(string json, string componentKey, out Vector3 origin, out Vector3 rotateXyz)
        {
            origin = Vector3.zero;
            rotateXyz = Vector3.zero;

            var blockMatch = Regex.Match(
                json,
                "\"" + Regex.Escape(componentKey) + "\"\\s*:\\s*\\{[^{}]*\"component_local\"\\s*:\\s*\\{([^}]*)\\}",
                RegexOptions.Singleline);
            if (!blockMatch.Success) return false;

            string block = blockMatch.Groups[1].Value;
            bool hasOrigin = TryExtractVec3(block, "origin", out origin);
            bool hasRot = TryExtractVec3(block, "rotate_xyz", out rotateXyz);
            return hasOrigin || hasRot;
        }

        private static bool TryExtractVec3(string text, string key, out Vector3 vec)
        {
            vec = Vector3.zero;
            var m = Regex.Match(text, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\\[\\s*([^,\\]]+)\\s*,\\s*([^,\\]]+)\\s*,\\s*([^\\]]+)\\s*\\]");
            if (!m.Success) return false;
            var inv = CultureInfo.InvariantCulture;
            if (float.TryParse(m.Groups[1].Value.Trim(), NumberStyles.Float, inv, out float x) &&
                float.TryParse(m.Groups[2].Value.Trim(), NumberStyles.Float, inv, out float y) &&
                float.TryParse(m.Groups[3].Value.Trim(), NumberStyles.Float, inv, out float z))
            {
                vec = new Vector3(x, y, z);
                return true;
            }
            return false;
        }

        private static List<string> ExtractJsonStringArray(string json, string key)
        {
            var result = new List<string>();
            var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\\[([^\\]]*)\\]", RegexOptions.Singleline);
            if (!m.Success) return result;
            foreach (Match sm in Regex.Matches(m.Groups[1].Value, "\"([^\"]+)\""))
            {
                result.Add(sm.Groups[1].Value.Replace("\\\\", "\\"));
            }
            return result;
        }

        private static GameObject CreateBoxHandFallback(VRHandSide side)
        {
            var root = new GameObject($"VRHand_BoxFallback_{side}");
            Color bodyColor = side == VRHandSide.Left
                ? new Color(0.28f, 0.34f, 0.38f, 1f)
                : new Color(0.32f, 0.38f, 0.34f, 1f);

            var shader = Shader.Find("Standard") ?? Shader.Find("Unlit/Color");

            var visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = "CubeVisual";
            visual.transform.SetParent(root.transform, false);
            visual.transform.localScale = new Vector3(0.085f, 0.06f, 0.12f);
            visual.transform.localPosition = new Vector3(0f, 0f, 0.02f);
            var col = visual.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            var rend = visual.GetComponent<Renderer>();
            if (rend != null && shader != null)
            {
                var mat = new Material(shader) { color = bodyColor };
                rend.material = mat;
            }

            var tip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            tip.name = "PointerTip";
            tip.transform.SetParent(root.transform, false);
            tip.transform.localScale = new Vector3(0.022f, 0.022f, 0.04f);
            tip.transform.localPosition = new Vector3(0f, 0.01f, 0.09f);
            var tipCol = tip.GetComponent<Collider>();
            if (tipCol != null) UnityEngine.Object.Destroy(tipCol);
            var tipRend = tip.GetComponent<Renderer>();
            if (tipRend != null && shader != null)
            {
                var mat = new Material(shader) { color = new Color(0.85f, 0.35f, 0.2f, 1f) };
                tipRend.material = mat;
            }

            return root;
        }
    }
}
