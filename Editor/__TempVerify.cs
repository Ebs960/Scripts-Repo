using System;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

[InitializeOnLoad]
static class __TempVerify
{
    const string Out = @"C:\Users\emman\.copilot\session-state\37a955d5-217b-44d2-9ae9-98f0062c02f4\files\verify.txt";
    static __TempVerify() { if (!EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.delayCall += Run; }

    static void Run()
    {
        var sb = new StringBuilder();
        try { RenderCheck(sb); } catch (Exception e) { sb.AppendLine("RENDER EXCEPTION " + e); }
        foreach (var name in new[] { "HudReadabilityTests", "ResearchTreeLayoutTests", "AncientUnitBattleTests", "BattlePreviewPrefabTests" })
        {
            try { RunFixture(name, sb); } catch (Exception e) { sb.AppendLine("FIXTURE EXCEPTION " + name + " " + e); }
        }
        System.IO.File.WriteAllText(Out, sb.ToString());
    }

    static void RunFixture(string typeName, StringBuilder sb)
    {
        var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(typeName)).FirstOrDefault(t => t != null);
        if (type == null) { sb.AppendLine("MISSING " + typeName); return; }
        MethodInfo Find(string attr) => type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).FirstOrDefault(m => m.GetCustomAttributes().Any(a => a.GetType().Name == attr));
        var setUp = Find("SetUpAttribute"); var tearDown = Find("TearDownAttribute");
        foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            var attrs = method.GetCustomAttributes().ToArray();
            if (attrs.Any(a => a.GetType().Name == "UnityTestAttribute")) { sb.AppendLine($"SKIP {typeName}.{method.Name} (UnityTest)"); continue; }
            var cases = attrs.Where(a => a.GetType().Name == "TestCaseAttribute").Select(a => (object[])a.GetType().GetProperty("Arguments").GetValue(a)).ToList();
            if (attrs.Any(a => a.GetType().Name == "TestAttribute"))
            {
                if (method.GetParameters().Length > 0) { sb.AppendLine($"SKIP {typeName}.{method.Name} (combinatorial)"); continue; }
                cases.Add(Array.Empty<object>());
            }
            foreach (var args in cases)
            {
                var ps = method.GetParameters();
                var converted = args.Select((v, i) => v == null || ps[i].ParameterType.IsInstanceOfType(v) ? v : ps[i].ParameterType.IsEnum ? Enum.ToObject(ps[i].ParameterType, v) : Convert.ChangeType(v, ps[i].ParameterType)).ToArray();
                string label = $"{typeName}.{method.Name}({string.Join(",", args)})";
                var instance = Activator.CreateInstance(type);
                try
                {
                    setUp?.Invoke(instance, null);
                    method.Invoke(instance, converted);
                    sb.AppendLine("PASS " + label);
                }
                catch (TargetInvocationException e)
                {
                    var inner = e.InnerException;
                    if (inner != null && inner.GetType().Name == "SuccessException") sb.AppendLine("PASS " + label);
                    else sb.AppendLine("FAIL " + label + " :: " + inner?.GetType().Name + " " + inner?.Message);
                }
                finally { try { tearDown?.Invoke(instance, null); } catch (Exception e) { sb.AppendLine("TEARDOWN FAIL " + label + " " + e.InnerException?.Message); } }
            }
        }
    }

    static void RenderCheck(StringBuilder sb)
    {
        var mesh = (Mesh)typeof(BattleCellView).GetMethod("GetHexMesh", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
        var create = typeof(BattleBoardView).GetMethod("CreateMaterial", BindingFlags.Static | BindingFlags.NonPublic);
        var ground = (Material)create.Invoke(null, new object[] { false });
        var overlay = (Material)create.Invoke(null, new object[] { true });
        sb.AppendLine($"ground shader={ground.shader.name} supported={ground.shader.isSupported}; overlay shader={overlay.shader.name} queue={overlay.renderQueue}");
        var urp = Shader.Find("Universal Render Pipeline/Lit");
        Render(sb, "ground tint (0.2,0.6,0.2)", mesh, ground, new Color(.2f, .6f, .2f, 1f));
        Render(sb, "overlay (1,0.75,0.12,0.75)", mesh, overlay, new Color(1f, .75f, .12f, .75f));
        if (urp != null) Render(sb, "CONTROL old URP/Lit path", mesh, new Material(urp), new Color(.2f, .6f, .2f, 1f));
    }

    static void Render(StringBuilder sb, string label, Mesh mesh, Material material, Color color)
    {
        const int layer = 31;
        var origin = new Vector3(9000f, 9000f, 9000f);
        var hex = new GameObject("__verify_hex") { hideFlags = HideFlags.HideAndDontSave, layer = layer };
        hex.transform.position = origin; hex.transform.localScale = new Vector3(2f, .2f, 2f);
        hex.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = hex.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
        var block = new MaterialPropertyBlock(); block.SetColor("_BaseColor", color); block.SetColor("_UnlitColor", color); renderer.SetPropertyBlock(block);
        var camGo = new GameObject("__verify_cam") { hideFlags = HideFlags.HideAndDontSave };
        var cam = camGo.AddComponent<Camera>();
        cam.cullingMask = 1 << layer; cam.transform.position = origin + Vector3.up * 5f; cam.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
        cam.nearClipPlane = .1f; cam.farClipPlane = 50f; cam.fieldOfView = 40f;
        var hd = camGo.AddComponent<HDAdditionalCameraData>();
        hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color; hd.backgroundColorHDR = Color.black;
        var rt = new RenderTexture(64, 64, 24, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            var request = new RenderPipeline.StandardRequest { destination = rt };
            if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
            else { cam.targetTexture = rt; cam.Render(); }
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false); tex.ReadPixels(new Rect(0, 0, 64, 64), 0, 0); tex.Apply();
            RenderTexture.active = prev;
            Color c = tex.GetPixel(32, 32), corner = tex.GetPixel(1, 1);
            bool magenta = c.r > .6f && c.b > .6f && c.g < .35f;
            sb.AppendLine($"{label}: center={c} corner={corner} magenta={magenta}");
            UnityEngine.Object.DestroyImmediate(tex);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(hex); UnityEngine.Object.DestroyImmediate(camGo); rt.Release(); UnityEngine.Object.DestroyImmediate(rt);
        }
    }
}
