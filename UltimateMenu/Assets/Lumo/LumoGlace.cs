// MC LUMO: a faint reflection of yourself in windows, and help for the map mirrors. Part of LumoMoteur.cs.
#nullable disable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Lumo
{
    public partial class LumoMoteur
    {
        Camera _camGlace; bool _dansGlace;

        void JeterGlace() { if (_camGlace != null) Detruire(_camGlace.gameObject); _camGlace = null; }

        const float Bord = 1.08f; const int Cases = 6; // drawn a little wider than the screen (the head turns); the size changes by sixths
        // A window often fills a small part of the image: only that part is reflected. Returns false when no glass of this plane is on screen.
        bool Cadre(Matrix4x4 vp, Vector4 plan, out Vector4 c)
        {
            c = new Vector4(9f, 9f, -9f, -9f); Vector3 n = plan; int a = Mathf.Abs(n.x) > Mathf.Abs(n.y) ? Mathf.Abs(n.x) > Mathf.Abs(n.z) ? 0 : 2 : Mathf.Abs(n.y) > Mathf.Abs(n.z) ? 1 : 2, u = (a + 1) % 3, w = (a + 2) % 3;
            foreach (var v in _vitres)
            {
                if (v.Pans == null) continue; bool vu = false;
                foreach (var p in v.Pans)
                {
                    if (Mathf.Abs(Vector3.Dot(p.N, n)) < 0.99f || Mathf.Abs(Vector3.Dot(p.C, n) + plan.w) > 0.05f) continue; if (!vu) { var r = v.Objet.Jeu; if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) break; vu = true; }
                    for (int k = 0; k < 4; k++) // the 4 corners of this piece, placed on the glass
                    {
                        Vector3 q = default; q[u] = k == 0 || k == 3 ? p.Mi[u] : p.Ma[u]; q[w] = k < 2 ? p.Mi[w] : p.Ma[w]; q[a] = -(q[u] * n[u] + q[w] * n[w] + plan.w) / n[a]; _coins[k] = vp * new Vector4(q.x, q.y, q.z, 1f);
                    }
                    for (int k = 0; k < 4; k++)
                    {
                        Vector4 x = _coins[k], y = _coins[(k + 1) & 3]; if (x.w > 0.03f) Elargir(ref c, x); if (x.w > 0.03f != y.w > 0.03f) Elargir(ref c, Vector4.Lerp(x, y, (0.03f - x.w) / (y.w - x.w))); // part of it is behind us: clip it
                    }
                }
            }
            return c.x < 1f && c.z > -1f && c.y < 1f && c.w > -1f;
        }
        readonly Vector4[] _coins = new Vector4[4];
        static void Elargir(ref Vector4 c, Vector4 p) { float x = p.x / Mathf.Max(p.w, 0.001f), y = p.y / Mathf.Max(p.w, 0.001f); c.x = Mathf.Min(c.x, x); c.y = Mathf.Min(c.y, y); c.z = Mathf.Max(c.z, x); c.w = Mathf.Max(c.w, y); }
        static void Caler(float a, float b, ref int cases, out float centre, out float demi)
        {
            a = Mathf.Clamp(a - 0.06f, -Bord, Bord); b = Mathf.Clamp(b + 0.06f, -Bord, Bord); int besoin = Mathf.Clamp(Mathf.CeilToInt((b - a) / (2f * Bord) * Cases), 1, Cases); if (cases < besoin || cases > besoin + 1) cases = besoin;
            demi = Bord * cases / Cases; centre = Mathf.Clamp((a + b) * 0.5f, demi - Bord, Bord - demi);
        }

        // The reflection taken by a camera: one image per eye, and how to place it on the glass even if the head has moved.
        sealed class Reflexion { public readonly RenderTexture[] Image = new RenderTexture[2]; public readonly Matrix4x4[] Vers = new Matrix4x4[2]; public readonly Vector4[] Plan = new Vector4[2]; public readonly int[] Quand = { -9, -9 }, Large = new int[2], Haut = new int[2]; }

        // Drawing a reflection inside the player's image empties Unity's pass list, which hid the mod menu. Put it aside, then give it back.
        static readonly System.Reflection.FieldInfo FileUnity = typeof(ScriptableRenderer).GetField("m_ActiveRenderPassQueue", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        readonly List<ScriptableRenderPass> _deCote = new List<ScriptableRenderPass>();

        // Draws what is seen on the other side of the glass. In VR: one eye per frame, the other keeps its own. Returns false when there is nothing to see.
        bool Refleter(ScriptableRenderContext contexte, Camera vue, Vector3 p, Vector4 plan, Reflexion s, float q, bool alterne)
        {
            bool deux = vue.stereoEnabled, vu = false, regle = false; int large = deux ? UnityEngine.XR.XRSettings.eyeTextureWidth : vue.pixelWidth, haut = deux ? UnityEngine.XR.XRSettings.eyeTextureHeight : vue.pixelHeight, tour = Time.frameCount; Vector3 n = plan; Matrix4x4 m = default; bool culling = GL.invertCulling;
            Shader.SetGlobalFloat(IdVitreL, Mathf.Max(0f, Mathf.Log(Mathf.Max(1f, large * q * 0.0045f), 2f))); // the blur keeps the same width at every image size
            for (int e = 0; e < (deux ? 2 : 1); e++)
            {
                Matrix4x4 v = deux ? vue.GetStereoViewMatrix((Camera.StereoscopicEye)e) : vue.worldToCameraMatrix, pr = deux ? vue.GetStereoProjectionMatrix((Camera.StereoscopicEye)e) : vue.projectionMatrix;
                if (!Cadre(pr * v, plan, out var c)) continue; vu = true; bool bon = s.Image[e] != null && s.Image[e].IsCreated() && tour - s.Quand[e] < 2 && (s.Plan[e] - plan).sqrMagnitude < 1e-6f; if (bon && alterne && (deux ? (tour & 1) != e : (tour & 1) != 0)) continue;
                if (!regle)
                {
                    regle = true;
                    if (_camGlace == null)
                    {
                        var g = new GameObject("Lumo Camera miroir") { hideFlags = HideFlags.HideAndDontSave }; g.transform.SetParent(_go.transform, false); _camGlace = g.AddComponent<Camera>(); _camGlace.enabled = false;
                        var u = g.AddComponent<UniversalAdditionalCameraData>(); u.renderShadows = false; u.renderPostProcessing = false;
                    }
                    m = Matrix4x4.identity; for (int i = 0; i < 3; i++) { for (int j = 0; j < 3; j++) m[i, j] -= 2f * n[i] * n[j]; m[i, 3] = -2f * n[i] * plan.w; }
                    _camGlace.CopyFrom(vue); _camGlace.cameraType = CameraType.Game; _camGlace.stereoTargetEye = StereoTargetEyeMask.None; _camGlace.rect = new Rect(0, 0, 1, 1); _camGlace.useOcclusionCulling = false;
                    _camGlace.cullingMask = (vue.cullingMask | 1 << 22) & ~(1 << 19 | 1 << 27); // game layers: 22 = only in mirrors (your face), 19 and 27 = never in mirrors
                    _camGlace.transform.position = m.MultiplyPoint(vue.transform.position);
                }
                Caler(c.x, c.z, ref s.Large[e], out float cx, out float dx); Caler(c.y, c.w, ref s.Haut[e], out float cy, out float dy); int w = Mathf.Max(16, (int)(large * q * dx)), h = Mathf.Max(16, (int)(haut * q * dy));
                if (s.Image[e] == null || !s.Image[e].IsCreated() || s.Image[e].width != w || s.Image[e].height != h) { Jeter(ref s.Image[e]); s.Image[e] = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "Lumo miroir", hideFlags = HideFlags.HideAndDontSave, useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp }; }
                var k = Matrix4x4.identity; k.m00 = 1f / dx; k.m03 = -cx / dx; k.m11 = 1f / dy; k.m13 = -cy / dy; pr = k * pr; var moitie = Matrix4x4.identity; moitie.m00 = moitie.m11 = moitie.m03 = moitie.m13 = 0.5f; s.Vers[e] = moitie * pr * v; s.Plan[e] = plan; s.Quand[e] = tour;
                var file = FileUnity == null ? null : FileUnity.GetValue(Moteur(_camGlace, out _)) as List<ScriptableRenderPass>; _deCote.Clear(); if (file != null) { _deCote.AddRange(file); file.Clear(); }
                _dansGlace = true;
                try
                {
                    _camGlace.targetTexture = s.Image[e]; _camGlace.worldToCameraMatrix = v * m; _camGlace.projectionMatrix = pr; Vector3 pc = _camGlace.worldToCameraMatrix.MultiplyPoint(p + n * 0.01f), nc = _camGlace.worldToCameraMatrix.MultiplyVector(n).normalized; // cut what is behind the glass
                    _camGlace.projectionMatrix = _camGlace.CalculateObliqueMatrix(new Vector4(nc.x, nc.y, nc.z, -Vector3.Dot(pc, nc)));
                    Preparer(contexte, _camGlace); GL.invertCulling = true; // Unity does not call us for this camera: set our effects ourselves
#pragma warning disable 618
                    UniversalRenderPipeline.RenderSingleCamera(contexte, _camGlace);
#pragma warning restore 618
                }
                finally { GL.invertCulling = culling; _dansGlace = false; if (file != null) { file.Clear(); file.AddRange(_deCote); _deCote.Clear(); } }
                s.Image[e].GenerateMips(); // smaller sizes give a soft blur
            }
            return vu;
        }

        // For a map mirror drawn by another script: call right before and right after it.
        public static void AvantMiroir(ScriptableRenderContext c, Camera miroir) { if (Actif != null && !Actif._dansGlace) Actif.Preparer(c, miroir); }
        public static void ApresMiroir(ScriptableRenderContext c, Camera vue) { if (Actif != null && Actif._courante == vue) Actif.Refaire(c); }

        // ---------- glass ----------
        struct Pan { public Vector3 N, C, Mi, Ma; public float D, Aire; }
        sealed class Vitre { public Dome Objet; public List<Pan> Pans; public int Face; }
        readonly List<Vitre> _vitres = new List<Vitre>(); readonly Dictionary<int, Material> _matVitre = new Dictionary<int, Material>(); Vector4 _planVitre; Vector3 _ouVitre; float _vuVitre, _tVitre;
        static readonly int IdVitreP = Shader.PropertyToID("_LumoVitreP"), IdVitreF = Shader.PropertyToID("_LumoVitreF"), IdVitreG = Shader.PropertyToID("_LumoVitreG"), IdVitreD = Shader.PropertyToID("_LumoVitreD"), IdVitreVG = Shader.PropertyToID("_LumoVitreVG"), IdVitreVD = Shader.PropertyToID("_LumoVitreVD"), IdVitreL = Shader.PropertyToID("_LumoVitreL");

        static bool EstVitre(Material m)
        {
            if (m == null || m.renderQueue < 2900 || !m.HasProperty("_DstBlend") || m.GetFloat("_DstBlend") != 10f) return false; string n = m.name.ToLowerInvariant();
            return (n.Contains("glass") || n.Contains("window")) && !n.Contains("hourglass") && !n.Contains("helmet") && !n.Contains("water");
        }
        void VoirVitre(MeshRenderer r, Material m)
        {
            if (_vitres.Exists(x => x.Objet.Jeu == r)) return; var f = r.GetComponent<MeshFilter>(); Vector3 t = r.bounds.size; if (f == null || f.sharedMesh == null || r.isPartOfStaticBatch || Mathf.Max(t.x, Mathf.Max(t.y, t.z)) < 0.25f) return;
            _vitres.Add(new Vitre { Objet = new Dome { Jeu = r }, Face = m.HasProperty("_Cull") ? (int)m.GetFloat("_Cull") : 2 });
        }
        void JeterVitres()
        {
            foreach (var v in _vitres) Rendre(v.Objet); _vitres.Clear(); foreach (var m in _matVitre.Values) Detruire(m); _matVitre.Clear(); _vuVitre = 0f;
        }

        // The large flat parts of a window: where you can see yourself.
        static List<Pan> Pans(MeshRenderer r)
        {
            var l = new List<Pan>(); var mesh = r.GetComponent<MeshFilter>().sharedMesh; if (mesh.vertexCount > 60000) return l;
            Vector3[] s; int[] t;
            if (mesh.isReadable) { s = mesh.vertices; t = mesh.triangles; }
            else
            {
                // the game keeps this shape on the graphics card only: ask for it once
                if (mesh.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32) return l; int flux = mesh.GetVertexAttributeStream(VertexAttribute.Position), dec = mesh.GetVertexAttributeOffset(VertexAttribute.Position); s = new Vector3[mesh.vertexCount];
                using (var b = mesh.GetVertexBuffer(flux)) { var o = new byte[b.count * b.stride]; b.GetData(o); for (int i = 0; i < s.Length; i++) { int k = i * b.stride + dec; s[i] = new Vector3(System.BitConverter.ToSingle(o, k), System.BitConverter.ToSingle(o, k + 4), System.BitConverter.ToSingle(o, k + 8)); } }
                using (var b = mesh.GetIndexBuffer()) { var o = new byte[b.count * b.stride]; b.GetData(o); t = new int[b.count]; for (int i = 0; i < t.Length; i++) t[i] = b.stride == 2 ? System.BitConverter.ToUInt16(o, i * 2) : System.BitConverter.ToInt32(o, i * 4); }
            }
            var m = r.localToWorldMatrix; for (int i = 0; i < s.Length; i++) s[i] = m.MultiplyPoint3x4(s[i]);
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                Vector3 a = s[t[i]], b = s[t[i + 1]], c = s[t[i + 2]], n = Vector3.Cross(b - a, c - a); float aire = n.magnitude * 0.5f; if (aire < 0.004f) continue; n /= aire * 2f; float d = -Vector3.Dot(n, a); Vector3 q = (a + b + c) / 3f; bool mis = false;
                for (int k = 0; k < l.Count && !mis; k++) { var x = l[k]; if (Vector3.Dot(x.N, n) > 0.998f && Mathf.Abs(Vector3.Dot(n, x.C) + d) < 0.02f && (x.C - q).sqrMagnitude < 12f) { x.C = (x.C * x.Aire + q * aire) / (x.Aire + aire); x.Aire += aire; x.Mi = Vector3.Min(x.Mi, Vector3.Min(a, Vector3.Min(b, c))); x.Ma = Vector3.Max(x.Ma, Vector3.Max(a, Vector3.Max(b, c))); l[k] = x; mis = true; } }
                if (!mis && l.Count < 600) l.Add(new Pan { N = n, C = q, D = d, Aire = aire, Mi = Vector3.Min(a, Vector3.Min(b, c)), Ma = Vector3.Max(a, Vector3.Max(b, c)) });
            }
            l.RemoveAll(x => x.Aire < 0.02f); return l;
        }

        // Picks the window in front of the player and takes its reflection.
        // Other cameras (PC screen, tablet) use the window picked by the player. Returns the reflection strength for this camera.
        float Vitrer(ScriptableRenderContext contexte, Camera vue, Niveau q, Reflexion s, bool choisir, bool alterne)
        {
            Vector3 plan = _planVitre; if (choisir) { ChoisirVitre(vue, q); plan = _planVitre; } if (_vuVitre <= 0f || !_pres.Prete) return 0f;
            Vector3 o = vue.transform.position, e = _ouVitre - o; if (Vector3.Dot(o, plan) + _planVitre.w <= 0.02f || !choisir && (e.sqrMagnitude > 200f || Vector3.Dot(e, vue.transform.forward) < 0f)) { if (choisir) _vuVitre = 0f; return 0f; }
            if (!Refleter(contexte, vue, _ouVitre, _planVitre, s, q.Vitre, alterne)) return 0f; Shader.SetGlobalVector(IdVitreP, _planVitre);
            if (s.Image[0] != null) { Shader.SetGlobalTexture(IdVitreG, s.Image[0]); Shader.SetGlobalMatrix(IdVitreVG, s.Vers[0]); } if (s.Image[1] != null) { Shader.SetGlobalTexture(IdVitreD, s.Image[1]); Shader.SetGlobalMatrix(IdVitreVD, s.Vers[1]); } return _vuVitre;
        }
        void ChoisirVitre(Camera vue, Niveau q)
        {
            bool oui = q.Vitre > 0f && vitres > 0f && vitreShader != null; if (!oui) { if (_vitres.Count > 0 && _vitres.Exists(x => x.Objet.Lumo != null)) foreach (var v in _vitres) Rendre(v.Objet); _vuVitre = 0f; return; }
            Vector3 oeil = vue.transform.position, devant = vue.transform.forward; float mieux = 1e9f; Pan choix = default; int lus = 0;
            for (int i = _vitres.Count - 1; i >= 0; i--)
            {
                var v = _vitres[i]; var r = v.Objet.Jeu; if (r == null) { Rendre(v.Objet); _vitres.RemoveAt(i); continue; }
                if (!_matVitre.TryGetValue(v.Face, out var mat)) { mat = new Material(vitreShader) { hideFlags = HideFlags.HideAndDontSave }; mat.SetFloat("_LumoFace", v.Face); if (_stereo) mat.EnableKeyword("UM_STEREO"); _matVitre[v.Face] = mat; }
                if (v.Objet.Lumo == null) v.Objet.Lumo = Ecran("Vitre", mat, r.transform, r.GetComponent<MeshFilter>().sharedMesh); v.Objet.Lumo.enabled = r.enabled && !r.forceRenderingOff; if (!r.enabled || !r.gameObject.activeInHierarchy || r.bounds.SqrDistance(oeil) > 81f) continue;
                if (v.Pans == null) { if (lus++ > 0 && Application.isPlaying) continue; try { v.Pans = Pans((MeshRenderer)r); } catch (System.Exception) { v.Pans = new List<Pan>(); } }
                foreach (var p in v.Pans)
                {
                    if (p.Aire < 0.12f) continue; float cote = Vector3.Dot(oeil, p.N) + p.D; if (v.Face == 2 ? cote < 0.03f : Mathf.Abs(cote) < 0.03f) continue; Vector3 e = p.C - oeil; float loin = e.magnitude, face = Vector3.Dot(e / Mathf.Max(loin, 0.01f), devant); if (loin > 9f || face < 0.25f) continue;
                    float note = loin * (1.6f - face) / Mathf.Min(1f, 0.4f + p.Aire); if (Mathf.Abs(Vector3.Dot(p.N, _planVitre) - 1f) < 0.002f && (p.C - _ouVitre).sqrMagnitude < 0.01f) note *= 0.75f; // keep the same window while it still fits
                    if (note < mieux) { mieux = note; choix = p; if (cote < 0f) { choix.N = -p.N; choix.D = -p.D; } }
                }
            }
            float t = Time.realtimeSinceStartup, dt = Application.isPlaying ? Mathf.Min(t - _tVitre, 0.1f) : 1f; _tVitre = t; bool trouve = mieux < 1e8f, meme = trouve && _vuVitre > 0f && Vector3.Dot(choix.N, _planVitre) > 0.999f && Mathf.Abs(choix.D - _planVitre.w) < 0.02f;
            if (meme || trouve && _vuVitre <= 0f) { _planVitre = new Vector4(choix.N.x, choix.N.y, choix.N.z, choix.D); _ouVitre = choix.C; _vuVitre = Mathf.Min(1f, Mathf.Max(_vuVitre, 0.001f) + dt * 4f); } else _vuVitre = Mathf.Max(0f, _vuVitre - dt * 5f); // changes window smoothly
        }
    }
}
