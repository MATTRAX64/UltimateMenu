// MC LUMO: quick image effects (brightness, colors, contrast, warmth, glow, dark edges, blur). Part of LumoMoteur.cs.
// They replace Unity's own, which the game ships without. All in the middle = nothing more is drawn.
#nullable disable
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Lumo
{
    public partial class LumoMoteur
    {
        Material _matEffets; readonly PasseFlou _passeFlou = new PasseFlou(); readonly PasseCouleurs _passeCouleurs = new PasseCouleurs();
        static bool Bouge(float v, float milieu) => Mathf.Abs(v - milieu) > 0.004f;
        /// <summary>Is one of the color effects set? (if not, no extra pass)</summary>
        bool Colore => couleurs && _matEffets != null && essai == 0 && (Bouge(luminosite, 0f) || Bouge(eclat, 1f) || Bouge(contraste, 1f) || Bouge(chaleur, 0f) || Bouge(lueur, 0f) || Bouge(bordsSombres, 0f));
        /// <summary>Is the blur set? (the mod menu is then drawn after it, to stay readable)</summary>
        public bool FlouAllume => Floute;
        bool Floute => couleurs && _matEffets != null && essai == 0 && flou > 0.004f;

        static readonly int IdEfA = Shader.PropertyToID("_LumoEffetA"), IdEfB = Shader.PropertyToID("_LumoEffetB"), IdEfC = Shader.PropertyToID("_LumoEffetC"), IdEfT = Shader.PropertyToID("_LumoEffetT"), IdEfS = Shader.PropertyToID("_LumoEffetS"),
            IdEfR = Shader.PropertyToID("_LumoEffetR"), IdEfG = Shader.PropertyToID("_LumoEffetG"), IdEfBl = Shader.PropertyToID("_LumoEffetBl"), IdEfP = Shader.PropertyToID("_LumoEffetP"), IdFlou = Shader.PropertyToID("_LumoFlou");

        // All color settings fit in one mix, computed once per image.
        void ReglerCouleurs()
        {
            float k = contraste <= 1f ? Mathf.Lerp(0.55f, 1f, contraste) : Mathf.Lerp(1f, 1.5f, contraste - 1f), s = eclat <= 1f ? eclat : 1f + (eclat - 1f) * 0.9f, t = chaleur; Vector3 clarte = new Vector3(0.2126f, 0.7152f, 0.0722f), teinte = new Vector3(1f + 0.13f * t, 1f + 0.015f * t, 1f - 0.17f * t); teinte /= Vector3.Dot(clarte, teinte);
            Vector4 Ligne(int i) { Vector3 l = clarte * (1f - s); l[i] += s; l *= k * teinte[i]; return new Vector4(l.x, l.y, l.z, 0.42f * (1f - k)); }
            float g = Mathf.Pow(2f, luminosite * (luminosite > 0f ? 2f : 1.4f)); _matEffets.SetVector(IdEfR, Ligne(0)); _matEffets.SetVector(IdEfG, Ligne(1)); _matEffets.SetVector(IdEfBl, Ligne(2)); _matEffets.SetVector(IdEfP, new Vector4(g, Mathf.Max(0f, g - 1f), lueur * 0.9f, bordsSombres * 0.95f));
        }

        sealed class Etage { public Material M; public Mesh F; public TextureHandle A, B, C; public Vector4 T, S; public int Passe; }
        static Vector4 Mesure(RenderTextureDescriptor d) => new Vector4(1f / d.width, 1f / d.height, d.width, d.height);
        static RenderTextureDescriptor Simple(UniversalCameraData c, GraphicsFormat f, int k) { var d = c.cameraTargetDescriptor; d.width = Mathf.Max(1, d.width / k); d.height = Mathf.Max(1, d.height / k); d.depthStencilFormat = GraphicsFormat.None; d.msaaSamples = 1; d.bindMS = false; d.useDynamicScale = false; d.graphicsFormat = f; return d; }
        static void Etape(RenderGraph g, Material m, Mesh forme, int passe, string nom, TextureHandle cible, Vector4 t, Vector4 s, TextureHandle a, TextureHandle b = default, TextureHandle c = default, TextureHandle prof = default)
        {
            using (var r = g.AddRasterRenderPass<Etage>(nom, out var p))
            {
                p.M = m; p.F = forme; p.A = a; p.B = b; p.C = c; p.T = t; p.S = s; p.Passe = passe; r.UseTexture(a); if (b.IsValid()) r.UseTexture(b); if (c.IsValid()) r.UseTexture(c); if (prof.IsValid()) r.UseTexture(prof); r.UseAllGlobalTextures(true); r.SetRenderAttachment(cible, 0, AccessFlags.WriteAll); r.AllowGlobalStateModification(true); r.AllowPassCulling(false);
                r.SetRenderFunc((Etage x, RasterGraphContext k) => { k.cmd.SetGlobalVector(IdEfT, x.T); k.cmd.SetGlobalVector(IdEfS, x.S); k.cmd.SetGlobalTexture(IdEfA, x.A); if (x.B.IsValid()) k.cmd.SetGlobalTexture(IdEfB, x.B); if (x.C.IsValid()) k.cmd.SetGlobalTexture(IdEfC, x.C); k.cmd.DrawMesh(x.F, Matrix4x4.identity, x.M, 0, x.Passe); });
            }
        }
        // The image made smaller and blurrier: 1/4, 1/8, 1/16, then back up. "fin" is soft, "large" is very blurry.
        static void Adoucir(RenderGraph g, UniversalCameraData cam, Material m, Mesh forme, TextureHandle image, float seuil, out TextureHandle fin, out TextureHandle large)
        {
            RenderTextureDescriptor d0 = cam.cameraTargetDescriptor, d1 = Simple(cam, GraphicsFormat.B10G11R11_UFloatPack32, 4), d2 = Simple(cam, d1.graphicsFormat, 8), d3 = Simple(cam, d1.graphicsFormat, 16); TextureHandle T(RenderTextureDescriptor d, string n) => UniversalRenderer.CreateRenderGraphTexture(g, d, n, false, FilterMode.Bilinear);
            TextureHandle a = T(d1, "_LumoEffet4"), b = T(d2, "_LumoEffet8"), c = T(d3, "_LumoEffet16"); large = T(d2, "_LumoEffet8b"); fin = T(d1, "_LumoEffet4b"); Vector4 P(RenderTextureDescriptor d, float s, float w) => new Vector4(1f / d.width, 1f / d.height, s, w);
            Etape(g, m, forme, 0, "Lumo effets petit", a, Mesure(d1), P(d0, seuil, 0f), image); Etape(g, m, forme, 1, "Lumo effets 8", b, Mesure(d2), P(d1, 0f, 0f), a); Etape(g, m, forme, 1, "Lumo effets 16", c, Mesure(d3), P(d2, 0f, 0f), b);
            Etape(g, m, forme, 2, "Lumo effets remonte 8", large, Mesure(d2), P(d3, 0f, 0.6f), c, b); if (seuil > 0f) Etape(g, m, forme, 2, "Lumo effets remonte 4", fin, Mesure(d1), P(d2, 0f, 0.65f), large, a); else Etape(g, m, forme, 1, "Lumo effets doux 4", fin, Mesure(d1), P(d1, 0f, 0f), a);
        }

        // The blur runs after transparent objects, so game texts and screens are blurred too. The mod menu is drawn right after and stays sharp.
        sealed class PasseFlou : ScriptableRenderPass
        {
            public Material Mat; public Mesh Forme;
            public PasseFlou() { renderPassEvent = RenderPassEvent.AfterRenderingTransparents; requiresIntermediateTexture = true; ConfigureInput(ScriptableRenderPassInput.Depth); }
            public override void RecordRenderGraph(RenderGraph g, ContextContainer c)
            {
                var r = c.Get<UniversalResourceData>(); if (Mat == null || r.isActiveTargetBackBuffer || !r.activeColorTexture.IsValid()) return; var cam = c.Get<UniversalCameraData>(); var i = g.GetRenderTargetInfo(r.activeColorTexture); var d = Simple(cam, i.format, 1);
                Adoucir(g, cam, Mat, Forme, r.activeColorTexture, 0f, out var fin, out var large); TextureHandle image = UniversalRenderer.CreateRenderGraphTexture(g, d, "_LumoFloue", false, FilterMode.Bilinear); Etape(g, Mat, Forme, 3, "Lumo flou", image, Mesure(d), Vector4.zero, r.activeColorTexture, fin, large, r.cameraDepthTexture);
                if (i.msaaSamples > 1) g.AddBlitPass(image, r.activeColorTexture, Vector2.one, Vector2.zero, passName: "Lumo flou repose"); else r.cameraColor = image; // with antialiasing (Low mode), the next passes need the same image as before
            }
        }
        // Colors: at the very end, on the full image.
        sealed class PasseCouleurs : ScriptableRenderPass
        {
            public Material Mat; public Mesh Forme; public bool Lueur;
            public PasseCouleurs() { renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing; requiresIntermediateTexture = true; }
            public override void RecordRenderGraph(RenderGraph g, ContextContainer c)
            {
                var r = c.Get<UniversalResourceData>(); if (Mat == null || r.isActiveTargetBackBuffer || !r.activeColorTexture.IsValid()) return; var cam = c.Get<UniversalCameraData>(); var d = Simple(cam, g.GetRenderTargetInfo(r.activeColorTexture).format, 1);
                TextureHandle fin = default; if (Lueur) Adoucir(g, cam, Mat, Forme, r.activeColorTexture, 0.45f, out fin, out _); TextureHandle image = UniversalRenderer.CreateRenderGraphTexture(g, d, "_LumoColoree", false, FilterMode.Bilinear);
                Etape(g, Mat, Forme, 4, "Lumo couleurs", image, Mesure(d), Vector4.zero, r.activeColorTexture, fin); r.cameraColor = image;
            }
        }
    }
}
