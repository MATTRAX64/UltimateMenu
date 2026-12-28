// MC LUMO: the same image everywhere (headset, PC screen, filming tablet), and the light in the air. Part of LumoMoteur.cs.
#nullable disable
using System.Collections.Generic;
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
        // ---------- what each camera is for ----------
        // Joueur: what you see (headset, or screen without one). It places the shadows and the bounced light.
        // Ecran: the PC screen while playing in VR. Film: the recording tablet. Both get exactly the same effects.
        // Rien: an image nobody sees, or a copy of a finished image: never add the effects twice.
        enum Role { Joueur, Ecran, Film, Petit, Miroir, Rien }
        public static System.Func<Camera, bool> Filme; // the mod lists the recording cameras here
        sealed class Suivie { public Camera Cam; public float Vu; public readonly Reflexion Vitre = new Reflexion(); public RTHandle Brute; public PasseBrute Copie; }
        readonly Dictionary<int, Suivie> _suivies = new Dictionary<int, Suivie>(); static Camera[] _toutes = new Camera[16];
        float _dernierCasque = -9f; int _imageJoueur = -1; Camera _joueur;

        // Mirrors. 1 = the map mirror in Unity: same effects as the player. 2 = the game's mirror (cameras under a "Mirror" object): left untouched.
        readonly Dictionary<int, int> _miroirs = new Dictionary<int, int>();
        static bool Nomme(string n) => n.IndexOf("miroir", System.StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("mirror", System.StringComparison.OrdinalIgnoreCase) >= 0;
        int Mirant(Camera c)
        {
            int id = c.GetInstanceID(); if (_miroirs.TryGetValue(id, out int m)) return m; if (_miroirs.Count > 200) _miroirs.Clear(); m = Nomme(c.name) ? 1 : 0;
            if (m == 0 && c.targetTexture != null && !c.stereoEnabled && !(Filme != null && Filme(c))) for (var t = c.transform.parent; t != null && m == 0; t = t.parent) if (Nomme(t.name)) m = 2;
            return _miroirs[id] = m;
        }

        Role RoleDe(Camera cam)
        {
            if (_dansGlace) return Role.Miroir; int miroir = Mirant(cam); if (miroir > 0) return miroir == 1 ? Role.Miroir : Role.Rien; float t = Time.realtimeSinceStartup;
            if (!Application.isPlaying) return cam.targetTexture == null || t - _dernierePrincipale > 0.5f ? Role.Joueur : Role.Ecran;
            if (cam.cullingMask == 0) return Role.Rien; // draws nothing: it copies a finished image
            if (cam.stereoEnabled) { _dernierCasque = t; return Role.Joueur; }
            if (cam.targetTexture != null) return Filme != null && Filme(cam) ? Role.Film : t - _dernierePrincipale > 0.5f ? Role.Joueur : Role.Petit;
            if (Recouverte(cam)) return Role.Rien; if (t - _dernierCasque < 0.5f) return Role.Ecran;
            if (_imageJoueur == Time.frameCount && _joueur != cam) return Role.Ecran; _imageJoueur = Time.frameCount; _joueur = cam; return Role.Joueur;
        }

        // Without a headset the game draws the screen twice: the second camera covers the first, so the first gets no effects.
        static bool Recouverte(Camera cam)
        {
            if (Camera.allCamerasCount > _toutes.Length) _toutes = new Camera[Camera.allCamerasCount + 8]; int n = Camera.GetAllCameras(_toutes); bool oui = false;
            for (int i = 0; i < n && !oui; i++)
            {
                var c = _toutes[i]; oui = c != cam && c.depth > cam.depth && c.targetTexture == null && !c.stereoEnabled && c.cameraType == CameraType.Game && c.targetDisplay == cam.targetDisplay && (c.clearFlags == CameraClearFlags.Skybox || c.clearFlags == CameraClearFlags.SolidColor)
                    && c.rect.width >= 1f && c.rect.height >= 1f && (!c.TryGetComponent(out UniversalAdditionalCameraData d) || d.renderType == CameraRenderType.Base);
            }
            System.Array.Clear(_toutes, 0, n); return oui;
        }

        Suivie Suivre(Camera cam)
        {
            int id = cam.GetInstanceID(); float t = Time.realtimeSinceStartup;
            if (!_suivies.TryGetValue(id, out var s))
            {
                _suivies[id] = s = new Suivie { Cam = cam };
                List<int> vieux = null; foreach (var x in _suivies) if (x.Value.Cam == null) (vieux ??= new List<int>()).Add(x.Key); if (vieux != null) foreach (int k in vieux) { Vider(_suivies[k]); _suivies.Remove(k); }
            }
            s.Vu = t; return s;
        }
        static void Vider(Suivie s) { for (int i = 0; i < 2; i++) Jeter(ref s.Vitre.Image[i]); s.Brute?.Release(); s.Brute = null; }

        void RendreCameras() { foreach (var s in _suivies.Values) Vider(s); _suivies.Clear(); _miroirs.Clear(); _joueur = null; }

        // The tablet's small screen gets the image before colors, or they would be applied twice.
        /// <summary>Image of the filming camera before the final colors (null when colors are off).</summary>
        public RenderTexture ImageBrute(Camera film) => Colore && film != null && _suivies.TryGetValue(film.GetInstanceID(), out var s) && Time.realtimeSinceStartup - s.Vu < 1f && s.Brute != null ? s.Brute.rt : null;
        sealed class PasseBrute : ScriptableRenderPass
        {
            public Suivie S;
            public PasseBrute() { renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing; requiresIntermediateTexture = true; }
            public override void RecordRenderGraph(RenderGraph g, ContextContainer c)
            {
                var r = c.Get<UniversalResourceData>(); if (r.isActiveTargetBackBuffer || !r.activeColorTexture.IsValid()) return;
                var d = c.Get<UniversalCameraData>().cameraTargetDescriptor; d.depthStencilFormat = GraphicsFormat.None; d.msaaSamples = 1; d.useDynamicScale = false; RenderingUtils.ReAllocateHandleIfNeeded(ref S.Brute, d, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "Lumo image de la tablette");
                g.AddBlitPass(r.activeColorTexture, g.ImportTexture(S.Brute), Vector2.one, Vector2.zero, passName: "Lumo tablette");
            }
        }

        // ---------- light in the air ----------
        // Computed at half size, then smoothed along the edges: no layers, no grain, and cheaper.
        sealed class PasseAir : ScriptableRenderPass
        {
            public Material Mat; public Mesh Forme; public int Taille; static readonly int IdTex = Shader.PropertyToID("_LumoAirTex"), IdT = Shader.PropertyToID("_LumoAirT"), IdSens = Shader.PropertyToID("_LumoAirSens");
            sealed class Donnees { public Material M; public Mesh F; public TextureHandle Source; public Vector4 T, Sens; public int Passe; }
            public PasseAir() { renderPassEvent = RenderPassEvent.BeforeRenderingTransparents; ConfigureInput(ScriptableRenderPassInput.Depth); }
            public override void RecordRenderGraph(RenderGraph g, ContextContainer c)
            {
                if (Mat == null) return; var r = c.Get<UniversalResourceData>(); var d = c.Get<UniversalCameraData>().cameraTargetDescriptor; int k = Taille > 0 ? Taille : 2; d.width = Mathf.Max(1, d.width / k); d.height = Mathf.Max(1, d.height / k); d.depthStencilFormat = GraphicsFormat.None; d.msaaSamples = 1; d.graphicsFormat = GraphicsFormat.R16G16B16A16_SFloat;
                Vector4 t = new Vector4(1f / d.width, 1f / d.height, d.width, d.height); TextureHandle a = UniversalRenderer.CreateRenderGraphTexture(g, d, "_LumoAirA", false, FilterMode.Bilinear), b = UniversalRenderer.CreateRenderGraphTexture(g, d, "_LumoAirB", false, FilterMode.Bilinear);
                Etape(g, r, TextureHandle.nullHandle, a, t, Vector4.zero, 1, "Lumo air", false); if (Taille > 0) { Etape(g, r, a, b, t, new Vector4(1, 1, 1, 0), 2, "Lumo air lissage", true); return; } // the small image already has the distances: one pass is enough
                Etape(g, r, a, b, t, new Vector4(1, 0, 0, 0), 2, "Lumo air lissage 1", false); Etape(g, r, b, a, t, new Vector4(0, 1, 0, 0), 2, "Lumo air lissage 2", true);
            }
            void Etape(RenderGraph g, UniversalResourceData r, TextureHandle source, TextureHandle cible, Vector4 t, Vector4 sens, int passe, string nom, bool fin)
            {
                using (var b = g.AddRasterRenderPass<Donnees>(nom, out var p))
                {
                    p.M = Mat; p.F = Forme; p.Source = source; p.T = t; p.Sens = sens; p.Passe = passe; if (source.IsValid()) b.UseTexture(source); if (r.cameraDepthTexture.IsValid()) b.UseTexture(r.cameraDepthTexture); b.UseAllGlobalTextures(true);
                    b.SetRenderAttachment(cible, 0, AccessFlags.WriteAll); b.AllowGlobalStateModification(true); b.AllowPassCulling(false); if (fin) b.SetGlobalTextureAfterPass(cible, IdTex);
                    b.SetRenderFunc((Donnees x, RasterGraphContext k) => { k.cmd.SetGlobalVector(IdT, x.T); k.cmd.SetGlobalVector(IdSens, x.Sens); if (x.Source.IsValid()) k.cmd.SetGlobalTexture(IdTex, x.Source); k.cmd.DrawMesh(x.F, Matrix4x4.identity, x.M, 0, x.Passe); });
                }
            }
        }
        readonly PasseAir _passeAir = new PasseAir();

        // ---------- materials ----------
        sealed class PasseInfos : ScriptableRenderPass
        {
            public LumoMoteur Moteur; public Material Fond; sealed class Donnees { public LumoMoteur L; public Material M; public XRPass Casque; }
            public PasseInfos() { renderPassEvent = RenderPassEvent.BeforeRenderingTransparents; ConfigureInput(ScriptableRenderPassInput.Depth); }
            public override void RecordRenderGraph(RenderGraph g, ContextContainer c)
            {
                var r = c.Get<UniversalResourceData>(); bool prof = r.cameraDepthTexture.IsValid();
                using (var b = g.AddUnsafePass<Donnees>("Lumo matieres", out var p))
                {
                    p.L = Moteur; p.M = prof ? Fond : null; p.Casque = c.Get<UniversalCameraData>().xr; if (prof) b.UseTexture(r.cameraDepthTexture); b.UseAllGlobalTextures(true); b.AllowGlobalStateModification(true); b.AllowPassCulling(false);
                    b.SetRenderFunc((Donnees x, UnsafeGraphContext k) => { var cmd = CommandBufferHelpers.GetNativeCommandBuffer(k.cmd); bool casque = x.Casque != null && x.Casque.enabled; if (casque) x.Casque.StopSinglePass(cmd); x.L.PeindreInfos(cmd, x.M); if (casque) x.Casque.StartSinglePass(cmd); }); // one eye after the other
                }
            }
        }
        readonly PasseInfos _passeInfos = new PasseInfos();

        // ---------- small image ----------
        // Shadows, visible sky, dark corners, bounced light and soft reflections: computed on 4 times fewer points, then placed along the edges. See LumoDemi.hlsl.
        static readonly int IdDemiOn = Shader.PropertyToID("_LumoDemiOn");
        sealed class PasseDemi : ScriptableRenderPass
        {
            public Material Lumiere, Reflets; public Mesh Forme; public int Taille = 2; static readonly int IdA = Shader.PropertyToID("_LumoDemi"), IdE = Shader.PropertyToID("_LumoDemiE"), IdR = Shader.PropertyToID("_LumoDemiR"), IdT = Shader.PropertyToID("_LumoDemiT");
            sealed class Donnees { public Material M; public Mesh F; public TextureHandle Source; public Vector4 T; public int Passe, IdSource; public bool Fin; }
            public PasseDemi() { renderPassEvent = RenderPassEvent.BeforeRenderingTransparents; ConfigureInput(ScriptableRenderPassInput.Depth); }
            public override void RecordRenderGraph(RenderGraph g, ContextContainer c)
            {
                if (Lumiere == null) return; var r = c.Get<UniversalResourceData>(); var d = c.Get<UniversalCameraData>().cameraTargetDescriptor; d.width = Mathf.Max(1, d.width / Taille); d.height = Mathf.Max(1, d.height / Taille); d.depthStencilFormat = GraphicsFormat.None; d.msaaSamples = 1; d.bindMS = false; d.graphicsFormat = GraphicsFormat.R16G16B16A16_SFloat;
                Vector4 t = new Vector4(1f / d.width, 1f / d.height, d.width, d.height); TextureHandle a = UniversalRenderer.CreateRenderGraphTexture(g, d, "_LumoDemiBrut", false, FilterMode.Bilinear), b = UniversalRenderer.CreateRenderGraphTexture(g, d, "_LumoDemi", false, FilterMode.Bilinear), m = UniversalRenderer.CreateRenderGraphTexture(g, d, "_LumoDemiR", false, FilterMode.Bilinear);
                d.graphicsFormat = GraphicsFormat.B10G11R11_UFloatPack32; TextureHandle e = UniversalRenderer.CreateRenderGraphTexture(g, d, "_LumoDemiE", false, FilterMode.Bilinear);
                Etape(g, r, Lumiere, 2, "Lumo petite lumiere", TextureHandle.nullHandle, a, 0, e, t, false); Etape(g, r, Lumiere, 3, "Lumo petite lumiere lissee", a, b, IdA, TextureHandle.nullHandle, t, Reflets == null);
                if (Reflets != null) { d.graphicsFormat = GraphicsFormat.R16G16B16A16_SFloat; TextureHandle brut = UniversalRenderer.CreateRenderGraphTexture(g, d, "_LumoDemiRBrut", false, FilterMode.Bilinear); Etape(g, r, Reflets, 2, "Lumo petits reflets", TextureHandle.nullHandle, brut, IdR, TextureHandle.nullHandle, t, false); Etape(g, r, Reflets, 3, "Lumo petits reflets lisses", brut, m, IdR, TextureHandle.nullHandle, t, true); }
            }
            void Etape(RenderGraph g, UniversalResourceData r, Material mat, int passe, string nom, TextureHandle source, TextureHandle cible, int id, TextureHandle cible2, Vector4 t, bool fin)
            {
                using (var b = g.AddRasterRenderPass<Donnees>(nom, out var p))
                {
                    p.M = mat; p.F = Forme; p.Source = source; p.T = t; p.Passe = passe; p.Fin = fin; p.IdSource = id; if (source.IsValid()) b.UseTexture(source); if (r.cameraDepthTexture.IsValid()) b.UseTexture(r.cameraDepthTexture); if (r.cameraOpaqueTexture.IsValid()) b.UseTexture(r.cameraOpaqueTexture); b.UseAllGlobalTextures(true);
                    b.SetRenderAttachment(cible, 0, AccessFlags.WriteAll); if (cible2.IsValid()) { b.SetRenderAttachment(cible2, 1, AccessFlags.WriteAll); b.SetGlobalTextureAfterPass(cible2, IdE); } b.AllowGlobalStateModification(true); b.AllowPassCulling(false); if (id != 0) b.SetGlobalTextureAfterPass(cible, id);
                    b.SetRenderFunc((Donnees x, RasterGraphContext k) => { k.cmd.SetGlobalVector(IdT, x.T); if (x.Source.IsValid()) k.cmd.SetGlobalTexture(x.IdSource, x.Source); k.cmd.DrawMesh(x.F, Matrix4x4.identity, x.M, 0, x.Passe); if (x.Fin) k.cmd.SetGlobalFloat(IdDemiOn, 1f); });
                }
            }
        }
        readonly PasseDemi _passeDemi = new PasseDemi();

        // ---------- the image in one pass ----------
        // The map is drawn with antialiasing. Then: 1) sort the distances of each pixel (and drop what is behind the sky dome); 2) one pass makes the finished image.
        // Water, glass, texts and menu are drawn on this simple image, not on every sample of every pixel.
        static readonly int IdImage = Shader.PropertyToID("_CameraOpaqueTexture"), IdProf = Shader.PropertyToID("_CameraDepthTexture"), IdProche = Shader.PropertyToID("_LumoProche"), IdProfMs = Shader.PropertyToID("_LumoProfMS"), IdMorceaux = Shader.PropertyToID("_LumoMorceaux"), IdDome = Shader.PropertyToID("_LumoDome"), IdDomeOn = Shader.PropertyToID("_LumoDomeOn");
        sealed class PasseTri : ScriptableRenderPass
        {
            public Material Mat, Dome; public Mesh Forme; public readonly List<(Mesh, Matrix4x4, Renderer)> Domes = new List<(Mesh, Matrix4x4, Renderer)>();
            sealed class Donnees { public Material M; public Mesh F; public TextureHandle Source, Dome; public float N; public List<(Mesh, Matrix4x4, Renderer)> L; }
            public PasseTri() { renderPassEvent = RenderPassEvent.BeforeRenderingTransparents; requiresIntermediateTexture = true; ConfigureInput(ScriptableRenderPassInput.Depth); }
            public override void RecordRenderGraph(RenderGraph g, ContextContainer c)
            {
                var r = c.Get<UniversalResourceData>(); if (r.isActiveTargetBackBuffer || !r.cameraDepth.IsValid()) return; var t = g.GetRenderTargetInfo(r.cameraDepth); bool ms = t.msaaSamples > 1 && t.bindMS;
                var d = c.Get<UniversalCameraData>().cameraTargetDescriptor; d.depthStencilFormat = GraphicsFormat.None; d.msaaSamples = 1; d.bindMS = false; d.graphicsFormat = GraphicsFormat.R32_SFloat; TextureHandle dome = TextureHandle.nullHandle;
                if (Domes.Count > 0)
                {
                    var petit = d; petit.width = Mathf.Max(1, (d.width + 3) / 4); petit.height = Mathf.Max(1, (d.height + 3) / 4); dome = UniversalRenderer.CreateRenderGraphTexture(g, petit, "_LumoDome", true, FilterMode.Point); // the dome is far and smooth: four times smaller is enough
                    using (var b = g.AddRasterRenderPass<Donnees>("Lumo dome", out var p))
                    {
                        p.M = Dome; p.L = Domes; b.SetRenderAttachment(dome, 0, AccessFlags.Write); /* not WriteAll: the graphics card must keep what is already there */ b.AllowPassCulling(false);
                        b.SetRenderFunc((Donnees x, RasterGraphContext k) => { foreach (var (f, m, rendu) in x.L) if (f != null) for (int i = 0; i < f.subMeshCount; i++) k.cmd.DrawMesh(f, m, x.M, i, 1); else if (rendu != null) for (int i = 0; i < rendu.sharedMaterials.Length; i++) k.cmd.DrawRenderer(rendu, x.M, i, 1); });
                    }
                }
                TextureHandle loin = UniversalRenderer.CreateRenderGraphTexture(g, d, "_LumoLoin", false, FilterMode.Point); d.graphicsFormat = GraphicsFormat.R32G32_SFloat; TextureHandle pres = UniversalRenderer.CreateRenderGraphTexture(g, d, "_LumoProche", false, FilterMode.Point);
                using (var b = g.AddRasterRenderPass<Donnees>("Lumo tri", out var p))
                {
                    p.M = Mat; p.F = Forme; p.Source = ms ? r.cameraDepth : r.cameraDepthTexture; p.Dome = dome; p.N = ms ? t.msaaSamples : 1; if (p.Source.IsValid()) b.UseTexture(p.Source); if (dome.IsValid()) b.UseTexture(dome); b.UseTexture(r.activeColorTexture); b.SetRenderAttachment(loin, 0, AccessFlags.WriteAll); b.SetRenderAttachment(pres, 1, AccessFlags.WriteAll); b.AllowGlobalStateModification(true); b.AllowPassCulling(false);
                    b.SetGlobalTextureAfterPass(loin, IdProf); b.SetGlobalTextureAfterPass(pres, IdProche); b.SetGlobalTextureAfterPass(r.activeColorTexture, IdImage); // the map image, read by the next passes and by the water
                    b.SetRenderFunc((Donnees x, RasterGraphContext k) => { if (x.N > 1f) k.cmd.SetGlobalTexture(IdProfMs, x.Source); else k.cmd.SetGlobalTexture(IdProf, x.Source); if (x.Dome.IsValid()) k.cmd.SetGlobalTexture(IdDome, x.Dome); k.cmd.SetGlobalFloat(IdDomeOn, x.Dome.IsValid() ? 1f : 0f); k.cmd.SetGlobalFloat(IdMorceaux, x.N); if (x.N > 1f) k.cmd.SetGlobalFloat(IdBords, 2f); k.cmd.DrawMesh(x.F, Matrix4x4.identity, x.M, 0, x.N > 1f ? 5 : 6); });
                }
            }
        }
        sealed class PasseUnique : ScriptableRenderPass
        {
            public Material Mat; public Mesh Forme; sealed class Donnees { public Material M; public Mesh F; }
            public PasseUnique() { renderPassEvent = RenderPassEvent.BeforeRenderingTransparents; requiresIntermediateTexture = true; ConfigureInput(ScriptableRenderPassInput.Depth); }
            public override void RecordRenderGraph(RenderGraph g, ContextContainer c)
            {
                var r = c.Get<UniversalResourceData>(); if (Mat == null || r.isActiveTargetBackBuffer || !r.cameraDepth.IsValid()) return; var d = c.Get<UniversalCameraData>().cameraTargetDescriptor; d.msaaSamples = 1; d.bindMS = false;
                d.depthStencilFormat = GraphicsFormat.None; d.graphicsFormat = g.GetRenderTargetInfo(r.activeColorTexture).format; TextureHandle image = UniversalRenderer.CreateRenderGraphTexture(g, d, "_LumoFinie", false, FilterMode.Bilinear);
                d.graphicsFormat = GraphicsFormat.None; d.depthStencilFormat = g.GetRenderTargetInfo(r.cameraDepth).format; TextureHandle prof = UniversalRenderer.CreateRenderGraphTexture(g, d, "_LumoFinieProfondeur", true, FilterMode.Point);
                using (var b = g.AddRasterRenderPass<Donnees>("Lumo image finie", out var p))
                {
                    p.M = Mat; p.F = Forme; b.UseTexture(r.activeColorTexture); b.UseAllGlobalTextures(true); b.SetRenderAttachment(image, 0, AccessFlags.WriteAll); b.SetRenderAttachmentDepth(prof, AccessFlags.WriteAll); b.AllowGlobalStateModification(true); b.AllowPassCulling(false);
                    b.SetRenderFunc((Donnees x, RasterGraphContext k) => k.cmd.DrawMesh(x.F, Matrix4x4.identity, x.M, 0, 4));
                }
                r.cameraColor = image; r.cameraDepth = prof; // the rest (water, glass, texts, final colors) goes on the finished image
            }
        }
        // Without a read after the transparent objects, Unity drops the depth of the finished image.
        sealed class PasseGarde : ScriptableRenderPass
        {
            sealed class Donnees { public Material M; }
            public PasseGarde() { renderPassEvent = RenderPassEvent.AfterRenderingTransparents; }
            public override void RecordRenderGraph(RenderGraph g, ContextContainer c)
            {
                var r = c.Get<UniversalResourceData>(); if (!r.cameraDepth.IsValid()) return;
                using (var b = g.AddUnsafePass<Donnees>("Lumo garde", out var p)) { b.UseTexture(r.cameraDepth); b.AllowPassCulling(false); b.SetRenderFunc((Donnees x, UnsafeGraphContext k) => { }); }
            }
        }
        readonly PasseGarde _passeGarde = new PasseGarde(); readonly PasseTri _passeTri = new PasseTri(); readonly PasseUnique _passeUnique = new PasseUnique();
        // A menu camera stacked on this one continues on Unity's image: keep the old path then.
        static bool Empilee(UniversalAdditionalCameraData d) { if (d == null) return false; var l = d.cameraStack; if (l != null) foreach (var c in l) if (c != null && c.isActiveAndEnabled) return true; return false; }

        // ---------- the PC screen while playing in VR ----------
        // Drawn a little smaller, then enlarged. The headset size never changes: it is put back as soon as this camera is done.
        Camera _reduite; float _taillePleine;
        void Reduire(Camera cam)
        {
            var a = UniversalRenderPipeline.asset; if (a == null || _reduite != null) return; _taillePleine = a.renderScale; if (_taillePleine <= TailleEcran) return; _reduite = cam; a.renderScale = TailleEcran;
        }
        void Agrandir()
        {
            if (_reduite == null) return; _reduite = null; var a = UniversalRenderPipeline.asset; if (a == null) return; a.renderScale = _taillePleine; XRSystem.SetRenderScale(Mathf.Abs(1f - _taillePleine) < 0.05f ? 1f : _taillePleine);
        }

        // ---------- antialiasing ----------
        // The depth image only keeps the farthest sample, so edges showed through clouds and fog. The nearest one is kept here too.
        sealed class PasseBords : ScriptableRenderPass
        {
            public Material Mat; public Mesh Forme;
            sealed class Donnees { public Material M; public Mesh F; public TextureHandle Source; public float N; }
            public PasseBords() { renderPassEvent = RenderPassEvent.BeforeRenderingTransparents; ConfigureInput(ScriptableRenderPassInput.Depth); }
            public override void RecordRenderGraph(RenderGraph g, ContextContainer c)
            {
                if (Mat == null) return; var r = c.Get<UniversalResourceData>(); if (r.isActiveTargetBackBuffer || !r.cameraDepth.IsValid()) return; var t = g.GetRenderTargetInfo(r.cameraDepth); if (t.msaaSamples < 2 || !t.bindMS) return; // sample distances unreadable: effects look at the neighbour pixels
                var d = c.Get<UniversalCameraData>().cameraTargetDescriptor; d.depthStencilFormat = GraphicsFormat.None; d.msaaSamples = 1; d.bindMS = false; d.graphicsFormat = GraphicsFormat.R32_SFloat; TextureHandle cible = UniversalRenderer.CreateRenderGraphTexture(g, d, "_LumoProche", false, FilterMode.Point);
                using (var b = g.AddRasterRenderPass<Donnees>("Lumo bords", out var p))
                {
                    p.M = Mat; p.F = Forme; p.Source = r.cameraDepth; p.N = t.msaaSamples; b.UseTexture(r.cameraDepth); b.SetRenderAttachment(cible, 0, AccessFlags.WriteAll); b.AllowGlobalStateModification(true); b.AllowPassCulling(false); b.SetGlobalTextureAfterPass(cible, IdProche);
                    b.SetRenderFunc((Donnees x, RasterGraphContext k) => { k.cmd.SetGlobalTexture(IdProfMs, x.Source); k.cmd.SetGlobalFloat(IdMorceaux, x.N); k.cmd.SetGlobalFloat(IdBords, 2f); k.cmd.DrawMesh(x.F, Matrix4x4.identity, x.M, 0, 3); });
                }
            }
        }
        readonly PasseBords _passeBords = new PasseBords(); bool _lisse;

        // ---------- round clouds ----------
        // The cloud plan (small cells) is rounded once in a finer texture: reading it later costs almost nothing.
        RenderTexture _rondsRt, _boulesRt; float _cleRonds = -9f;
        static readonly int IdRonds = Shader.PropertyToID("_LumoNuagesRonds"), IdBoules = Shader.PropertyToID("_LumoBoules");
        static RenderTexture Plan(int t, RenderTextureFormat f, string nom) { var r = new RenderTexture(t, t, 0, f, RenderTextureReadWrite.Linear) { name = nom, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat }; r.Create(); return r; }
        void Arrondir()
        {
            if (_matNuages == null || nuages == null) { Shader.SetGlobalTexture(IdRonds, Texture2D.blackTexture); return; }
            float cle = Mathf.Round(QuantiteN * 200f) / 200f; bool neuf = _rondsRt == null || !_rondsRt.IsCreated() || _boulesRt == null || !_boulesRt.IsCreated(); if (neuf) { Jeter(ref _rondsRt); Jeter(ref _boulesRt); _rondsRt = Plan(1024, RenderTextureFormat.RHalf, "Lumo nuages ronds"); _boulesRt = Plan(512, RenderTextureFormat.RGHalf, "Lumo boules"); _cleRonds = -9f; }
            if (Mathf.Abs(cle - _cleRonds) > 1e-3f)
            {
                _cleRonds = cle; _cmd.Clear(); _cmd.SetRenderTarget(_rondsRt); _cmd.SetGlobalTexture(Id.Nuages, nuages); _cmd.SetGlobalVector("_LumoNuageQ", new Vector4(cle, 0, 0, 0)); _cmd.DrawMesh(_carre, Matrix4x4.identity, _matNuages, 0, 1); if (neuf) { _cmd.SetRenderTarget(_boulesRt); _cmd.DrawMesh(_carre, Matrix4x4.identity, _matNuages, 0, 2); } Graphics.ExecuteCommandBuffer(_cmd);
            }
            Shader.SetGlobalTexture(IdRonds, _rondsRt); Shader.SetGlobalTexture(IdBoules, _boulesRt);
        }
    }
}
