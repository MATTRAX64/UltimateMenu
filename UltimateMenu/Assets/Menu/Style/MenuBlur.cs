// Real blur behind the menu. The finished image is shrunk several times, then enlarged smoothly.
// VR / world menu: everything else is drawn first (lights, water, clouds), the result is blurred, and only then the menu is drawn on top.
#nullable disable
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

namespace UltimateMenu
{
    internal static class MenuBlur
    {
        internal const string ShaderName = "Hidden/UltimateMenu/MenuBlur";
        internal static Material Material;
        // 0 = light, 3 = very soft. The first value comes from the old slider (0 to 2).
        static int _level = Mathf.Clamp(MenuPrefs.GetInt("MUM_BlurLevel", Mathf.CeilToInt(MenuPrefs.GetFloat("MUM_MenuBlur", 1f) * 1.5f - .5f)), 0, 3);
        internal static int Level { get => _level; set { _level = Mathf.Clamp(value, 0, 3); MenuPrefs.SetInt("MUM_BlurLevel", _level); MenuPrefs.Save(); } }
        static readonly int SourceId = Shader.PropertyToID("_UM_BlurSource"), StepId = Shader.PropertyToID("_UM_BlurStep"), ResultId = Shader.PropertyToID("_UM_MenuBlur");
        sealed class BlurData { public Material M; public TextureHandle Source; public Vector4 Step; public int Pass; }

        // How many times the image is halved.
        static int Levels(int height) => Mathf.Clamp(Mathf.RoundToInt(Mathf.Log(Mathf.Max(height, 300) / 1080f, 2f) + 2.51f) + _level, 1, 7);
        // A strong blur stops at a quarter of the size: the last step was nearly half of the work and cannot be seen.
        static int LastStep(int levels) => levels >= 4 ? 2 : 1;
        internal static int Shrink(int height) => 1 << LastStep(Levels(height));

        // Returns the blurred copy of "source" (half or quarter size). When "target" is valid the result is written there.
        internal static TextureHandle Record(RenderGraph graph, TextureHandle source, RenderTextureDescriptor desc, TextureHandle target, bool global)
        {
            desc.depthStencilFormat = GraphicsFormat.None; desc.msaaSamples = 1; desc.useDynamicScale = false;
            int levels = Levels(desc.height), end = LastStep(levels); float width = _level == 0 ? .55f : 1f; // each level halves the image once more
            var sizes = new Vector2Int[levels + 1]; var images = new TextureHandle[levels + 1]; sizes[0] = new Vector2Int(desc.width, desc.height); images[0] = source;
            for (int i = 1; i <= levels; i++)
            {
                sizes[i] = new Vector2Int(Mathf.Max(1, sizes[i - 1].x / 2), Mathf.Max(1, sizes[i - 1].y / 2)); bool last = levels == 1 && target.IsValid();
                images[i] = last ? target : Texture(graph, desc, sizes[i]); Step(graph, images[i - 1], images[i], sizes[i - 1], width, 0, global && levels == 1);
            }
            TextureHandle result = images[levels];
            for (int i = levels - 1; i >= end; i--)
            {
                TextureHandle next = i == end && target.IsValid() ? target : Texture(graph, desc, sizes[i]); Step(graph, result, next, sizes[i + 1], width, 1, global && i == end); result = next;
            }
            return result;
        }
        static TextureHandle Texture(RenderGraph graph, RenderTextureDescriptor desc, Vector2Int size) { desc.width = size.x; desc.height = size.y; return UniversalRenderer.CreateRenderGraphTexture(graph, desc, "UltimateMenu blur", false, FilterMode.Bilinear); }
        static void Step(RenderGraph graph, TextureHandle source, TextureHandle target, Vector2Int size, float width, int pass, bool global)
        {
            using (var builder = graph.AddRasterRenderPass<BlurData>("UltimateMenu blur", out var data))
            {
                data.M = Material; data.Source = source; data.Step = new Vector4(1f / size.x, 1f / size.y, width, 0f); data.Pass = pass;
                builder.UseTexture(source); builder.SetRenderAttachment(target, 0, AccessFlags.WriteAll); builder.AllowGlobalStateModification(true); builder.AllowPassCulling(false);
                if (global) builder.SetGlobalTextureAfterPass(target, ResultId);
                builder.SetRenderFunc((BlurData d, RasterGraphContext c) => { c.cmd.SetGlobalTexture(SourceId, d.Source); c.cmd.SetGlobalVector(StepId, d.Step); c.cmd.DrawProcedural(Matrix4x4.identity, d.M, d.Pass, MeshTopology.Triangles, 3, 1); });
            }
        }

        // ---------- world menu ----------
        // The menu lives in the last sorting layer. URP is asked to skip that layer for this camera, and this pass draws it after the blur.
        static readonly FieldInfo TransparentPass = typeof(UniversalRenderer).GetField("m_RenderTransparentForwardPass", BindingFlags.Instance | BindingFlags.NonPublic), Filter = typeof(DrawObjectsPass).GetField("m_FilteringSettings", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly List<ShaderTagId> Tags = new List<ShaderTagId> { new ShaderTagId("SRPDefaultUnlit"), new ShaderTagId("UniversalForward"), new ShaderTagId("UniversalForwardOnly") };
        static readonly WorldPass World = new WorldPass(); static object _pass; static FilteringSettings _before; static Camera _camera;
        internal static short MenuLayer { get { var layers = SortingLayer.layers; return layers.Length > 1 ? (short)layers[layers.Length - 1].value : short.MinValue; } }

        // Call right before the camera renders. False = this camera cannot blur (the menu is then drawn the normal way).
        internal static bool Begin(Camera camera, UniversalAdditionalCameraData data, bool stereo, bool glass = true)
        {
            End(); short layer = MenuLayer;
            if (glass && Material == null || layer == short.MinValue || TransparentPass == null || Filter == null || !(data.scriptableRenderer is UniversalRenderer renderer)) return false;
            object pass = TransparentPass.GetValue(renderer); if (pass == null) return false;
            _before = (FilteringSettings)Filter.GetValue(pass); var without = _before; without.sortingLayerRange = new SortingLayerRange(short.MinValue, (short)(layer - 1));
            if (Material != null) { if (stereo) Material.EnableKeyword("UM_STEREO"); else Material.DisableKeyword("UM_STEREO"); }
            Filter.SetValue(pass, without); _pass = pass; _camera = camera; World.Layer = layer; World.Glass = glass; renderer.EnqueuePass(World); return true;
        }
        internal static void End() { if (_pass != null) Filter.SetValue(_pass, _before); _pass = null; _camera = null; }
        internal static void End(Camera camera) { if (camera == _camera) End(); }

        sealed class WorldPass : ScriptableRenderPass
        {
            internal short Layer; internal bool Glass; sealed class MenuData { public RendererListHandle List; }
            internal WorldPass() { renderPassEvent = RenderPassEvent.AfterRenderingTransparents + 1; /* after the image blur of the shader (Lumo): the menu stays sharp */ requiresIntermediateTexture = true; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var resources = frame.Get<UniversalResourceData>(); var camera = frame.Get<UniversalCameraData>(); var rendering = frame.Get<UniversalRenderingData>();
                if (Glass && !resources.isActiveTargetBackBuffer) Record(graph, resources.activeColorTexture, camera.cameraTargetDescriptor, TextureHandle.nullHandle, true);
                using (var builder = graph.AddRasterRenderPass<MenuData>("UltimateMenu world menu", out var data))
                {
                    var filter = new FilteringSettings(RenderQueueRange.transparent) { sortingLayerRange = new SortingLayerRange(Layer, short.MaxValue) };
                    data.List = graph.CreateRendererList(new RendererListParams(rendering.cullResults, RenderingUtils.CreateDrawingSettings(Tags, rendering, camera, frame.Get<UniversalLightData>(), SortingCriteria.CommonTransparent), filter));
                    builder.UseRendererList(data.List); builder.UseAllGlobalTextures(true); builder.SetRenderAttachment(resources.activeColorTexture, 0); builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.ReadWrite); builder.AllowPassCulling(false);
                    builder.SetRenderFunc((MenuData d, RasterGraphContext c) => c.cmd.DrawRendererList(d.List));
                }
            }
        }
    }
}
