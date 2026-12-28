// MC LUMO: recognizes the materials of the map and casts the rays. Part of LumoMoteur.cs.
#nullable disable
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Lumo
{
    public partial class LumoMoteur
    {
        // ---------- the game's water ----------
        // The game paints everything under water in light blue, even at night. Our water already gives the blue with depth, so its paint is removed, and given back when our water is off.
        static readonly int[] IdJeu = { Shader.PropertyToID("_GlobalWaterTintColor"), Shader.PropertyToID("_GlobalUnderwaterFogColor"), Shader.PropertyToID("_GlobalUnderwaterFogParams") }; static readonly int IdEauJeu = Shader.PropertyToID("_LumoEauJeu");
        readonly Vector4[] _jeuEau = new Vector4[3], _notreEau = new Vector4[3]; bool _eauPrise;
        void EauDuJeu(bool oui)
        {
            if (!oui && !_eauPrise) return;
            for (int i = 0; i < 3; i++)
            {
                Vector4 v = Shader.GetGlobalVector(IdJeu[i]); if (!_eauPrise || v != _notreEau[i]) _jeuEau[i] = v; // the game just changed it (other map)
                Vector4 j = _jeuEau[i], n = j; if (oui && i < 2 && j.z >= j.x) n.w = 0f; // lava, orange, keeps its color
                if (n != v) Shader.SetGlobalVector(IdJeu[i], n); _notreEau[i] = n;
            }
            Vector4 c = _jeuEau[1]; Shader.SetGlobalVector(IdEauJeu, new Vector4(c.x, c.y, c.z, oui && c.x + c.y + c.z > 0.01f ? 1f : 0f)); _eauPrise = oui;
        }

        // ---------- the 4 modes ----------
        // Low: sky, sun and water, very light. Medium: adds mirrors, dark corners and bounced light. High: reflections see the whole map, texture relief. Ultra: everything at maximum.
        struct Niveau { public int OmbrePres, OmbreLoin, Gouts, Air, Eau, Reflets, Cubes, Infos, Coins, Contact, Nuages, Rayons, UneSur; public bool Vie, NuageOmbre; public float Vitre, Relief, Matieres, Miroirs, TailleInfos; public int Demi; } // Demi = soft effects are computed on an image 2 or 3 times smaller (0 = no); Relief = relief distance (m), Matieres = distance for shiny materials, Miroirs = reflection distance, TailleInfos = size of the materials image (0 or 1 = full)
        static readonly Niveau[] Niveaux =
        {
            new Niveau { OmbrePres = 1024, OmbreLoin = 1024, Gouts = 4, Air = 0, Eau = 0, Reflets = 0, Cubes = 0, Infos = 0, Coins = 0, Contact = 0, Nuages = 8, Rayons = 0, UneSur = 1, Vie = false, NuageOmbre = false },
            new Niveau { OmbrePres = 2048, OmbreLoin = 2048, Gouts = 12, Air = 20, Eau = 14, Reflets = 14, Cubes = 16, Infos = 1, Coins = 6, Contact = 0, Nuages = 14, Rayons = 4, UneSur = 1, Vie = true, NuageOmbre = true, Vitre = 0.35f, Demi = 3, Relief = 12f, Matieres = 35f, Miroirs = 12f },
            new Niveau { OmbrePres = 2048, OmbreLoin = 4096, Gouts = 16, Air = 40, Eau = 26, Reflets = 22, Cubes = 40, Infos = 2, Coins = 12, Contact = 8, Nuages = 24, Rayons = 16, UneSur = 1, Vie = true, NuageOmbre = true, Vitre = 0.5f, Demi = 2, Relief = 22f, Matieres = 60f, Miroirs = 22f },
            new Niveau { OmbrePres = 4096, OmbreLoin = 4096, Gouts = 24, Air = 64, Eau = 40, Reflets = 36, Cubes = 110, Infos = 2, Coins = 18, Contact = 12, Nuages = 32, Rayons = 32, UneSur = 1, Vie = true, NuageOmbre = true, Vitre = 0.75f, Demi = 1, Relief = 40f, Matieres = 110f, Miroirs = 45f },
        };
        // The headset image is very fine: fewer steps are enough.
        static Niveau Casque(Niveau q) {
            if (q.Demi == 1) { q.OmbrePres = 2048; q.Gouts = 16; q.Air = 28; q.Eau = 28; q.Reflets = 24; q.Cubes = 64; q.Coins = 12; q.Contact = 8; q.Nuages = 24; q.Rayons = 16; q.Matieres = 75f; q.Relief = 28f; q.Miroirs = 35f; q.Demi = 2; q.TailleInfos = 0.85f; return q; } // ultra: barely lighter
            q.Cubes = Mathf.Min(q.Cubes, 28); q.Gouts = Mathf.Min(q.Gouts, 12); q.Air = Mathf.Min(q.Air, 16); q.Eau = Mathf.Min(q.Eau, 18); q.Reflets = Mathf.Min(q.Reflets, 16); q.Coins = Mathf.Min(q.Coins, 9); q.Contact = Mathf.Min(q.Contact, 6); q.Nuages = Mathf.Min(q.Nuages, 16); q.Rayons = Mathf.Min(q.Rayons, 4); q.Matieres = Mathf.Min(q.Matieres, 45f); q.Relief = Mathf.Min(q.Relief, 16f); bool moyen = q.Infos == 1; if (q.Demi > 0) q.Demi = 3; q.Miroirs *= 0.6f; q.TailleInfos = 0.7f; if (moyen) { q = Alleger(q, 1); q.Cubes = 0; q.Air = 10; q.Coins = 5; q.TailleInfos = 0.55f; } return q; } // medium: clearly lighter than high
        // The headset cannot keep up: soft or far effects are computed less finely. The sharpness of the image never changes.
        [HideInInspector] public int allege; // 0 = everything, 1 = a little less, 2 = even less (headset only)
        static Niveau Alleger(Niveau q, int n)
        {
            if (n < 1) return q; bool fort = n > 1; q.Gouts = Mathf.Min(q.Gouts, fort ? 6 : 8); q.Air = Mathf.Min(q.Air, fort ? 10 : 12); q.Nuages = Mathf.Min(q.Nuages, fort ? 10 : 12); q.Eau = Mathf.Min(q.Eau, fort ? 10 : 14); q.Reflets = Mathf.Min(q.Reflets, fort ? 10 : 12); q.Cubes = Mathf.Min(q.Cubes, fort ? 0 : 20);
            q.Coins = Mathf.Min(q.Coins, fort ? 5 : 6); q.Contact = Mathf.Min(q.Contact, fort ? 0 : 4); q.Relief = Mathf.Min(q.Relief, fort ? 8f : 12f); q.Matieres = Mathf.Min(q.Matieres, fort ? 25f : 35f); q.Miroirs = Mathf.Min(q.Miroirs, fort ? 5f : 8f); q.TailleInfos = fort ? 0.5f : 0.6f; return q;
        }
        // The PC screen while playing in VR: the same mood, lighter. The graphics card works for the headset first.
        const float TailleEcran = 0.62f;
        static Niveau Leger(Niveau q) { q.Gouts = Mathf.Min(q.Gouts, 8); q.Air = Mathf.Min(q.Air, 14); q.Eau = Mathf.Min(q.Eau, 10); q.Reflets = Mathf.Min(q.Reflets, 10); q.Cubes = 0; q.Coins = Mathf.Min(q.Coins, 5); q.Contact = 0; q.Nuages = Mathf.Min(q.Nuages, 12); q.Infos = Mathf.Min(q.Infos, 1); q.Relief = Mathf.Min(q.Relief, 10f); q.Matieres = Mathf.Min(q.Matieres, 30f); q.Miroirs = Mathf.Min(q.Miroirs, 7f); q.TailleInfos = 0.7f; if (q.Demi > 0) q.Demi = 3; return q; }

        // ---------- recognizing materials ----------
        // The game's light is painted in advance: nothing tells what shines. It is found with the material settings, its name, and its footstep sound.
        struct Regle { public string[] Mots; public float Brille, Metal, Lampe; public Regle(float b, float m, float l, params string[] mots) { Brille = b; Metal = m; Lampe = l; Mots = mots; } }
        static readonly Regle[] Regles =
        {
            new Regle(1.00f, 1, 0, "mirror", "chrome"),
            new Regle(0.80f, 0, 0, "ice", "icicle", "frozen", "glacier"),
            new Regle(0.70f, 0, 0, "crystal", "gem", "geode", "diamond", "amethyst"),
            new Regle(0.00f, 0, 2.2f, "lava", "magma"),
            new Regle(0.00f, 0, 1.8f, "flame", "fire", "neon", "ember"),
            new Regle(0.75f, 0, 0, "glass", "window", "windows"),
            new Regle(0.55f, 1, 0, "metal", "steel", "iron", "gold", "silver", "copper", "brass", "aluminum", "aluminium"),
            new Regle(0.22f, 1, 0, "corrugatedmetal", "corrugated", "metalgrate", "grate", "rust", "rusty"),
            new Regle(0.45f, 0, 0, "marble", "polished", "ceramic", "porcelain", "shiny", "glossy", "linoleum"),
            new Regle(0.60f, 0, 0, "wet", "slime", "goo", "puddle"),
            new Regle(0.00f, 0, 2.0f, "light", "lights", "lamp", "bulb", "lantern", "candle", "torch"),
            new Regle(0.25f, 0, 0, "plastic", "vinyl", "lacquer", "arcade"),
            // cosmetics: jewels and armor shine, glasses and helmets a little, fabric stays matte
            new Regle(0.65f, 1, 0, "crown", "medal", "trophy", "sword", "armor", "armour", "chain", "necklace", "earring", "earrings", "tiara", "coin", "bell", "shield", "dagger", "chainmail"),
            new Regle(0.72f, 0, 0, "visor", "goggles", "glasses", "sunglasses", "shades", "monocle", "lens", "jewel", "jewelry", "ruby", "emerald", "sapphire", "pearl", "bottle", "ornament", "ornaments", "bauble"),
            new Regle(0.42f, 0, 0, "helmet", "balloon", "balloons", "latex", "rubber", "candy", "candycane", "hoverboard", "guitar", "boots", "leather", "skateboard", "skate"),
            new Regle(0.36f, 0, 0, "tile", "tiles"), // tiles: a soft reflection, never a sharp mirror
        };
        // These materials are rough: never a mirror.
        static readonly string[] Rugueux = { "concrete", "cement", "asphalt", "road", "street", "sidewalk", "pavement", "brick", "rockwall", "canyon", "stone", "rock", "cliff", "dirt", "ground", "sand", "grass", "bark", "wood", "log", "plank", "hay", "carpet", "rug", "pillow", "couch", "fabric", "cloth", "snow", "leaf", "leaves", "gravel", "mud" };
        static readonly string[] SolsRugueux = { "concrete", "sand", "hay", "carpet", "rug", "pillow", "couch", "bark", "snow", "grass" }; // the footstep sound is less precise: only what is certain
        static bool Mat(string nom, string[] mots = null)
        {
            if (string.IsNullOrEmpty(nom)) return false; nom = nom.ToLowerInvariant();
            foreach (string x in mots ?? Rugueux) { int i = nom.IndexOf(x, System.StringComparison.Ordinal); if (i >= 0 && !(x == "log" && nom.IndexOf("logo", System.StringComparison.Ordinal) == i) && !(x == "rock" && nom.IndexOf("rocket", System.StringComparison.Ordinal) == i)) return true; }
            return false;
        }
        static bool Forte(int regle) => regle >= 0 && regle < 6 || regle == 10; // mirror, ice, crystal, lava, fire, glass, lamp: their name wins over "stone" or "wood"
        int _notes; // large shiny floors are written in the game log (40 at most): helps to fix the wrong ones
        void Noter(Material m, Renderer r, float brille, bool mat)
        {
            if (!Application.isPlaying || _notes >= 40 || brille < 0.2f && !mat) return; Vector3 t = r.bounds.size; if (t.x * t.z < 120f || t.y > 12f) return;
            _notes++; Debug.Log("[Lumo] sol " + (mat ? "mat" : "brillant " + brille.ToString("0.00")) + " : " + m.name + " | " + r.name + " | " + (Surface != null ? Surface(r) : null) + " | " + r.bounds.center.ToString("0") + " " + t.ToString("0"));
        }
        public static System.Func<Renderer, string> Surface; // the mod gives here the ground type known by the game ("ice", "metal", "wood"...)
        public static System.Func<Vector3, float> SurfaceEau; // the mod gives the water height when the head is in it (NaN otherwise)
        static readonly Dictionary<string, int> _parNom = new Dictionary<string, int>();
        static readonly StringBuilder _mot = new StringBuilder();
        static int Chercher(string nom) // rule number, -1 when nothing is known
        {
            if (string.IsNullOrEmpty(nom) || nom.StartsWith("UnityTempFile")) return -1; if (_parNom.TryGetValue(nom, out int n)) return n; n = -1; _mot.Clear();
            for (int i = 0; i <= nom.Length && n < 0; i++) // splits "IceFloor_02" into "ice", "floor"
            {
                char c = i < nom.Length ? nom[i] : '_'; bool coupe = !char.IsLetter(c) || char.IsUpper(c) && i > 0 && char.IsLower(nom[i - 1]);
                if (coupe && _mot.Length > 0) { string m = _mot.ToString(); _mot.Clear(); for (int r = 0; r < Regles.Length && n < 0; r++) foreach (string x in Regles[r].Mots) if (m == x || Colle(m, x)) { n = r; break; } }
                if (char.IsLetter(c)) _mot.Append(char.ToLowerInvariant(c));
            }
            return _parNom[nom] = n;
        }

        // A very vivid object (neon, crystal, letter, poster) lights a little around it. Not nature, nor fabric.
        static readonly string[] Naturels = { "grass", "leaf", "leaves", "foliage", "bush", "flower", "plant", "vine", "moss", "tree", "bark", "wood", "plank", "log", "trunk", "stump", "branch", "stone", "rock", "cliff", "brick", "sand", "dirt", "ground", "mud", "hay", "snow", "water", "rope", "carpet", "rug", "pillow", "cloth", "fabric", "curtain", "couch", "sofa", "fur", "skin", "floor", "wall", "forestatlas" };
        static bool Naturel(string nom) { if (string.IsNullOrEmpty(nom)) return false; nom = nom.ToLowerInvariant(); foreach (string x in Naturels) if (nom.Contains(x)) return true; return false; }

        // Texture relief by material: strong on stone, almost flat on ice.
        static readonly (float, string[])[] Reliefs =
        {
            (0.10f, new[] { "ice", "icicle", "glass", "window", "mirror", "crystal", "gem", "screen", "monitor", "sign", "poster", "logo", "text" }),
            (0.30f, new[] { "plastic", "vinyl", "porcelain", "ceramic", "chrome", "gold", "silver", "paint", "balloon" }),
            (0.60f, new[] { "metal", "steel", "iron", "copper", "snow", "marble", "tile", "plaster" }),
            (1.90f, new[] { "stone", "rock", "cliff", "boulder", "brick", "cobble", "gravel", "canyon", "cave", "ruin", "pebble" }),
            (1.60f, new[] { "wood", "plank", "log", "bark", "tree", "trunk", "stump", "branch", "crate", "barrel", "corrugated" }),
            (1.25f, new[] { "dirt", "ground", "mud", "grass", "leaf", "leaves", "moss", "hay", "sand", "carpet", "rug", "fabric", "cloth", "rope", "straw", "fur", "wool", "sweater", "hoodie", "shirt", "scarf", "beanie", "plush", "pillow", "jacket", "leather" }),
        };
        static float Relief(string nom)
        {
            if (string.IsNullOrEmpty(nom)) return -1f; nom = nom.ToLowerInvariant(); foreach (var (f, mots) in Reliefs) foreach (string x in mots) { int i = nom.IndexOf(x, System.StringComparison.Ordinal); if (i >= 0 && (x.Length > 3 || i == 0 || !char.IsLetter(nom[i - 1])) && (x != "ice" || i + 3 >= nom.Length || !char.IsLetter(nom[i + 3]) || nom.StartsWith("ice"))) return f; }
            return -1f;
        }

        // joined words: "mountainice", "treelights", "campfire"... except those that mean something else
        static bool Colle(string m, string x)
        {
            if (x == "ice") return m.StartsWith("ice") || m == "mountainice";
            if (x == "light" || x == "fire") return m.Length > x.Length + 2 && (m.EndsWith(x) || m.Contains(x + "s") && x == "light") && m != "skylight" && m != "sunlight" && m != "highlight" && m != "highlights" && m != "spotlight" && m != "daylight" && m != "flashlight";
            return x == "crystal" && m.StartsWith(x) || x == "metal" && (m.EndsWith(x) || m.StartsWith(x));
        }

        const int Plafond = 4000; // beyond that, old cards are forgotten (cosmetics of players who left)
        sealed class Info { public Material M, Jeu; public bool Speciale, Seule; public int Passe; } // Seule = the material moves the object by itself; Jeu = the real material, for a flame
        readonly Dictionary<(Material, int), Info> _infos = new Dictionary<(Material, int), Info>();
        public int Brillantes, Metaux, Lampes; // how many materials were recognized (shown in the menu)
        static float Val(Material m, string n, float d) => m.HasProperty(n) ? m.GetFloat(n) : d;
        static bool Mot(Material m, string n) => m.IsKeywordEnabled(n);

        // Objects merged by the game: where is the texture number? 0 = in the material, 1 = in the first UV, 2 = in the second.
        static int Source(Material m, Renderer r)
        {
            if (!Mot(m, "_USE_TEX_ARRAY_ATLAS") || !Mot(m, "_GT_BASE_MAP_ATLAS_SLICE_SOURCE__UV1_Z") && Val(m, "_BaseMap_AtlasSliceSource", 0) < 0.5f) return 0;
            Mesh f = r is SkinnedMeshRenderer s ? s.sharedMesh : r.TryGetComponent(out MeshFilter mf) ? mf.sharedMesh : null; if (f == null) return 0;
            return f.GetVertexAttributeDimension(VertexAttribute.TexCoord0) >= 3 ? 1 : f.GetVertexAttributeDimension(VertexAttribute.TexCoord1) >= 3 ? 2 : 0;
        }

        // Some objects move on the graphics card: flames, leaves, flags, palm trees... Drawing them ourselves would misplace them.
        // 0 = normal, 1 = moves by itself, 2 = flame
        readonly Dictionary<Material, int> _genres = new Dictionary<Material, int>();
        int Genre(Material m)
        {
            if (m == null || m.shader == null) return 0; if (_genres.TryGetValue(m, out int g)) return g; string s = m.shader.name;
            bool seule = Mot(m, "_VERTEX_ANIM_WAVE") || Mot(m, "_VERTEX_ANIM_FLAP") || Mot(m, "_VERTEX_ROTATE") || s.Contains("Wobble") || s.Contains("Elastic") || s.Contains("Ribbon") || s.Contains("Tentacle") || s.EndsWith("rotator");
            if (_genres.Count > Plafond) _genres.Clear(); return _genres[m] = !seule ? 0 : (s.Contains("Flame") || m.name.Contains("Flame")) && m.renderQueue <= 2500 ? 2 : 1;
        }
        static ShaderTagId _tagPasse; static ShaderTagId TagPasse { get { if (_tagPasse == default) _tagPasse = new ShaderTagId("LightMode"); return _tagPasse; } } // not at startup: Unity refuses
        static int PasseImage(Shader s) // the pass that draws the object in the game
        {
            for (int i = 0; i < s.passCount; i++) { string t = s.FindPassTagValue(i, TagPasse).name; if (t == "UniversalForward" || t == "UniversalForwardOnly" || t == "SRPDefaultUnlit") return i; } return 0;
        }

        Info Reconnaitre(Material m, Renderer r)
        {
            if (m == null || infosShader == null) return null;
            int regle = Chercher(m.name); bool mat = !Forte(regle) && Mat(m.name); if (mat) regle = -1; else { if (regle < 0 && Surface != null) regle = Chercher(Surface(r)); if (regle < 0) regle = Chercher(r.name); mat = regle < 0 && (Mat(r.name) || Surface != null && Mat(Surface(r), SolsRugueux)); }
            float rel = Relief(m.name); if (rel < 0f && Surface != null) rel = Relief(Surface(r)); if (rel < 0f) rel = Relief(r.name); if (rel < 0f) rel = 1f;
            int source = Source(m, r); bool vif = !Naturel(m.name) && !Naturel(r.name) && !(Surface != null && Naturel(Surface(r))) && !(EstVivant != null && EstVivant(r)); int fiche = ((regle * 100 + Mathf.RoundToInt(rel * 20f)) * 3 + source) * 2 + (vif ? 1 : 0); if (mat) fiche += 1000000; if (_infos.TryGetValue((m, fiche), out var o)) return o;
            float brille = 0, metal = 0, lampe = 0, masque = 0; if (regle >= 0) { brille = Regles[regle].Brille; metal = Regles[regle].Metal; lampe = Regles[regle].Lampe; }
            bool uber = m.shader.name.Contains("UberShader");
            if (Mot(m, "_REFLECTIONS") || Val(m, "_ReflectForce", 0) > 0) { float f = Mathf.Clamp01(m.HasProperty("_ReflectForce") ? Val(m, "_ReflectForce", 1) : Val(m, "_ReflectOpacity", 1)); if (f > 0.03f) { brille = Mathf.Max(brille, 0.35f + 0.35f * f); masque = 1; } }
            else if (Mot(m, "_GT_SPECULAR") || Mot(m, "_SPECULAR_HIGHLIGHT") || Mot(m, "_MATCAP") || Mot(m, "_CRYSTAL_EFFECT")) brille = Mathf.Max(brille, 0.3f);
            if (m.shader.name.EndsWith("/Lit")) { float l = Val(m, "_Smoothness", 0); if (l > 0.6f) brille = Mathf.Max(brille, l * 0.6f); if (Val(m, "_Metallic", 0) > 0.5f) { metal = 1; brille = Mathf.Max(brille, l); } }
            if (m.HasProperty("_EmissionColor") && (Mot(m, "_EMISSION") || Mot(m, "_EMISSIONTOGGLE_ON") || m.shader.name == "GorillaMap/Carte") && m.GetColor("_EmissionColor").maxColorComponent > 0.05f) lampe = 1f;
            string nomShader = m.shader.name; if (nomShader.Contains("Miroir") || nomShader.StartsWith("Unlit/") || m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") is RenderTexture || m.HasProperty("_MainTex") && m.GetTexture("_MainTex") is RenderTexture) { brille = metal = 0; lampe = 1; masque = 2; } // real mirror or screen of the game: left alone
            var n = new Material(infosShader) { hideFlags = HideFlags.HideAndDontSave }; n.CopyMatchingPropertiesFromMaterial(m); n.shaderKeywords = System.Array.Empty<string>();
            bool atlas = Mot(m, "_USE_TEX_ARRAY_ATLAS") && m.HasProperty("_BaseMap_Atlas") && m.GetTexture("_BaseMap_Atlas") is Texture2DArray, tranche = atlas && source > 0;
            if (uber && !Mot(m, "_USE_TEXTURE")) { atlas = false; n.SetTexture("_BaseMap", Texture2D.whiteTexture); }
            else if (!atlas && (!m.HasProperty("_BaseMap") || m.GetTexture("_BaseMap") == null) && m.HasProperty("_MainTex") && m.GetTexture("_MainTex") is Texture2D principale) n.SetTexture("_BaseMap", principale);
            if (!m.HasProperty("_BaseColor") && m.HasProperty("_Color")) n.SetColor("_BaseColor", m.GetColor("_Color"));
            bool coupe = m.renderQueue >= 2450 || Mot(m, "_ALPHATEST_ON"); n.SetFloat("_Cutoff", coupe ? Mathf.Max(0.05f, Val(m, "_Cutoff", 0.5f)) : 0f);
            n.SetFloat("_LumoAtlas", atlas ? 1 : 0); n.SetFloat("_LumoTranche", tranche ? source : 0); n.SetFloat("_LumoSommets", tranche || Mot(m, "_USE_VERTEX_COLOR") || Val(m, "_VertexColor", 0) > 0.5f ? 1 : 0);
            n.SetFloat("_LumoBrille", brille); n.SetFloat("_LumoMetal", metal); n.SetFloat("_LumoLampe", lampe); n.SetFloat("_LumoVif", vif && lampe <= 0f && masque < 2 ? 0.45f : 0f); n.SetFloat("_LumoMasque", Val(m, "_EmissionMaskByBaseMapAlpha", Val(m, "_EmissionMask", 0))); n.SetFloat("_LumoMasqueB", masque);
            var img = n.GetTexture(atlas ? "_BaseMap_Atlas" : "_BaseMap"); n.SetFloat("_LumoMips", img != null ? img.mipmapCount : 0f);
            n.SetFloat("_LumoMat", mat ? 1f : 0f); Noter(m, r, brille, mat);
            n.SetFloat("_LumoMuet", m.HasProperty("_MouthMap") && m.GetTexture("_MouthMap") != null ? 1f : 0f);
            n.SetFloat("_LumoRelief", masque == 2 ? 0f : rel * (1f - 0.75f * brille) * (lampe > 0f ? 0.4f : 1f));
            if (Mot(m, "_MAINTEX_ROTATE") || Mot(m, "_UV_WAVE_WARP") || Mot(m, "_UV_SHIFT")) n.SetFloat("_LumoRelief", 0f); // sliding texture: a fixed relief would not follow
            if (masque == 2) n.SetColor("_EmissionColor", new Color(4f, 4f, 4f)); if (brille > 0) Brillantes++; if (metal > 0) Metaux++; if (lampe > 0 && masque != 2) Lampes++;
            int genre = Genre(m); return _infos[(m, fiche)] = new Info { M = n, Speciale = brille > 0 || lampe > 0, Seule = genre > 0, Jeu = genre == 2 ? m : null, Passe = genre == 2 ? PasseImage(m.shader) : 0 };
        }
        static bool Baignee(Renderer r, Material m) => r.lightmapIndex >= 0 && r.lightmapIndex < 65534 || m != null && Mot(m, "_USE_DAY_NIGHT_LIGHTMAP"); // does it have painted light?

        // ---------- material images (one per camera, two for the headset) ----------
        sealed class Images { public RenderTexture A, B, C, F; public int W, H, N; public float Vu; }
        readonly List<Images> _images = new List<Images>(); readonly Plane[] _plans = new Plane[6]; readonly RenderTargetIdentifier[] _cibles = new RenderTargetIdentifier[3];
        static RenderTexture Toile(int w, int h, int n, GraphicsFormat f, bool profondeur, string nom)
        {
            var d = new RenderTextureDescriptor(w, h, f, profondeur ? GraphicsFormat.D32_SFloat : GraphicsFormat.None) { msaaSamples = 1, dimension = n > 1 ? TextureDimension.Tex2DArray : TextureDimension.Tex2D, volumeDepth = n };
            var t = new RenderTexture(d) { name = nom, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp }; t.Create(); return t;
        }
        static void Jeter(ref RenderTexture t) { if (t != null) { t.Release(); Detruire(t); } t = null; }

        void DessinerInfos(Camera cam, Niveau q, bool deuxYeux)
        {
            Shader.SetGlobalFloat(Id.InfoOn, 0f); if (q.Infos == 0 || infosShader == null || _objets.Count == 0) return;
            float ech = UniversalRenderPipeline.asset != null ? UniversalRenderPipeline.asset.renderScale : 1f; if (Mathf.Abs(1f - ech) < 0.05f) ech = 1f; /* Unity ignore ces petits ecarts */ int w = Mathf.Max(16, (int)(cam.pixelWidth * ech)), h = Mathf.Max(16, (int)(cam.pixelHeight * ech)), n = deuxYeux ? 2 : 1;
            if (deuxYeux && UnityEngine.XR.XRSettings.eyeTextureWidth > 0) { w = UnityEngine.XR.XRSettings.eyeTextureWidth; h = UnityEngine.XR.XRSettings.eyeTextureHeight; }
            if (q.TailleInfos > 0f && q.TailleInfos < 1f) { w = Mathf.CeilToInt(w * q.TailleInfos); h = Mathf.CeilToInt(h * q.TailleInfos); }
            Images im = null; float t = Time.realtimeSinceStartup;
            for (int i = _images.Count - 1; i >= 0; i--) { var x = _images[i]; if (x.W == w && x.H == h && x.N == n && x.A != null) im = x; else if (t - x.Vu > 5f || _images.Count > 4) { Jeter(ref x.A); Jeter(ref x.B); Jeter(ref x.C); Jeter(ref x.F); _images.RemoveAt(i); } }
            if (im == null) _images.Add(im = new Images { W = w, H = h, N = n, A = Toile(w, h, n, GraphicsFormat.R16G16B16A16_SFloat, true, "Lumo matieres A"), B = Toile(w, h, n, GraphicsFormat.R8G8B8A8_UNorm, false, "Lumo matieres B"), C = Toile(w, h, n, GraphicsFormat.R16G16_SFloat, false, "Lumo formes") });
            im.Vu = t; Vector3 oeil = cam.transform.position; _toiles = im;
            for (int e = 0; e < n; e++)
            {
                _vues[e] = n > 1 ? cam.GetStereoViewMatrix((Camera.StereoscopicEye)e) : cam.worldToCameraMatrix; _projs[e] = n > 1 ? cam.GetStereoProjectionMatrix((Camera.StereoscopicEye)e) : cam.projectionMatrix;
                GeometryUtility.CalculateFrustumPlanes(_projs[e] * _vues[e], _plans); for (int k = 0; k < 6; k++) { Vector3 a = _plans[k].normal; _bords[e * 6 + k] = new Vector4(a.x, a.y, a.z, _plans[k].distance); }
            }
            // Objects are picked once for both eyes.
            _visibles.Clear(); int couches = cam.cullingMask; bool feux = false;
            for (int k = 0; k < _objets.Count + _vivants.Count; k++)
            {
                bool vie = k >= _objets.Count; var o = vie ? _vivants[k - _objets.Count] : _objets[k]; if (o.I == null || (couches & o.Couche) == 0) continue; float loin = o.Loin(oeil); // players and their cosmetics too, when close
                if (loin > (vie ? 14f : q.Matieres) || o.Grand < loin * (o.Feu ? 0.003f : 0.012f) || !Dedans(o, 0) && (n < 2 || !Dedans(o, 6)) || !o.La) continue; o.Pres = loin; _visibles.Add(o); feux |= o.Feu;
            }
            _visibles.Sort(PlusPres); Shader.SetGlobalVector(IdRelief, new Vector4(oeil.x, oeil.y, oeil.z, q.Relief)); // nearest to farthest: what is hidden behind is not computed
            int nb = 0; foreach (var o in _visibles) for (int i = 0; i < o.I.Length; i++) if (o.I[i] != null && !o.I[i].Seule) nb++; Dessins = nb;
            if (feux) // a flame is drawn with its real material, exactly where it is seen. Only its distance is needed: a small image is enough.
            {
                if (im.F == null) im.F = Toile(w / 2, h / 2, n, GraphicsFormat.None, true, "Lumo flammes"); _cmd.Clear();
                for (int e = 0; e < n; e++)
                {
                    _cmd.SetRenderTarget(im.F, 0, CubemapFace.Unknown, n > 1 ? e : 0); _cmd.ClearRenderTarget(true, false, Color.clear, 1f); _cmd.SetViewProjectionMatrices(_vues[e], _projs[e]);
                    foreach (var o in _visibles) if (o.Feu) for (int i = 0; i < o.I.Length; i++) if (o.I[i]?.Jeu != null) { _cmd.DrawRenderer(o.R, o.I[i].Jeu, i, o.I[i].Passe); Dessins++; }
                }
                Graphics.ExecuteCommandBuffer(_cmd); Shader.SetGlobalTexture(IdInfoD, im.F, RenderTextureSubElement.Depth);
            }
            Shader.SetGlobalTexture(Id.InfoA, im.A); Shader.SetGlobalTexture(Id.InfoB, im.B); Shader.SetGlobalTexture(IdInfoC, im.C); Shader.SetGlobalFloat(IdFeux, feux ? 1f : 0f); Shader.SetGlobalFloat("_LumoInfoLoin", q.Matieres);
        }
        Images _toiles; static readonly int IdNumero = Shader.PropertyToID("_LumoNumero"), IdTailleInfos = Shader.PropertyToID("_LumoInfoT");

        // Draws the materials right after the map, from its distances: hidden parts are skipped, each pixel is computed once.
        void PeindreInfos(CommandBuffer c, Material fond)
        {
            var im = _toiles; if (im == null || im.A == null) return; int n = im.N; _cibles[0] = im.A; _cibles[1] = im.B; _cibles[2] = im.C;
            for (int e = 0; e < n; e++)
            {
                c.SetRenderTarget(_cibles, im.A, 0, CubemapFace.Unknown, n > 1 ? e : 0); c.ClearRenderTarget(true, true, Color.clear, 1f); if (fond != null) { c.SetGlobalFloat(IdNumero, e); c.SetGlobalVector(IdTailleInfos, new Vector4(im.W, im.H, 0, 0)); c.DrawMesh(_carre, Matrix4x4.identity, fond, 0, 4); } c.SetGlobalMatrix(Id.Vue, GL.GetGPUProjectionMatrix(_projs[e], true) * _vues[e]); int peint = -1, plat = -1;
                foreach (var o in _visibles)
                {
                    int s = o.Peint ? 1 : 0; if (s != peint) { peint = s; c.SetGlobalFloat(Id.SansBake, 1 - s); } int pl = o.Plat ? 1 : 0; if (pl != plat) { plat = pl; c.SetGlobalFloat(IdPlat, pl); }
                    for (int i = 0; i < o.I.Length; i++) if (o.I[i] != null && !o.I[i].Seule) c.DrawRenderer(o.R, o.I[i].M, i, 0);
                }
            }
            c.SetGlobalFloat(Id.InfoOn, 1f);
        }
        readonly Matrix4x4[] _vues = new Matrix4x4[2], _projs = new Matrix4x4[2]; readonly Vector4[] _bords = new Vector4[12]; readonly List<Objet> _visibles = new List<Objet>(); static readonly System.Comparison<Objet> PlusPres = (a, b) => a.Pres.CompareTo(b.Pres); static readonly int IdRelief = Shader.PropertyToID("_LumoReliefT");
        bool Dedans(Objet o, int debut) // is the object in this eye's view?
        {
            for (int k = debut; k < debut + 6; k++) { Vector4 p = _bords[k]; if (p.x * o.C.x + p.y * o.C.y + p.z * o.C.z + p.w + Mathf.Abs(p.x) * o.E.x + Mathf.Abs(p.y) * o.E.y + Mathf.Abs(p.z) * o.E.z < 0f) return false; } return true;
        }
        [HideInInspector] public int Dessins; static readonly int IdPlat = Shader.PropertyToID("_LumoPlat"), IdInfoC = Shader.PropertyToID("_LumoInfoC"), IdInfoD = Shader.PropertyToID("_LumoInfoD"), IdFeux = Shader.PropertyToID("_LumoFeux"), IdBords = Shader.PropertyToID("_LumoBords");

        // ---------- the map as cubes + the probes ----------
        const float Cube = 0.4f, PasBoite = Cube * 8f;
        RenderTexture _cubes, _cubesNeufs, _petite; readonly RenderTexture[] _sA = new RenderTexture[2], _sB = new RenderTexture[2];
        Vector3 _centre, _centreNeuf, _centreSondes; bool _cubesPrets, _enCours, _cubesPerime = true, _sondesNeuves = true; int _ouCube, _tour, _cote, _imageSonde = -1; List<Objet> _aCuber;
        static RenderTexture Volume3D(int x, int y, int z, GraphicsFormat f, FilterMode filtre, string nom)
        {
            var t = new RenderTexture(new RenderTextureDescriptor(x, y, f, GraphicsFormat.None) { dimension = TextureDimension.Tex3D, volumeDepth = z, enableRandomWrite = true, msaaSamples = 1 }) { name = nom, hideFlags = HideFlags.HideAndDontSave, filterMode = filtre, wrapMode = TextureWrapMode.Repeat }; t.Create(); return t;
        }
        void JeterRayons()
        {
            Jeter(ref _cubes); Jeter(ref _cubesNeufs); Jeter(ref _petite); for (int i = 0; i < 2; i++) { Jeter(ref _sA[i]); Jeter(ref _sB[i]); } _cubesPrets = _enCours = false; _cubesPerime = _sondesNeuves = true;
            foreach (var x in _images) { Jeter(ref x.A); Jeter(ref x.B); Jeter(ref x.C); Jeter(ref x.F); } _images.Clear(); foreach (var i in _infos.Values) if (i != null) Detruire(i.M); _infos.Clear(); _fiches.Clear(); Brillantes = Metaux = Lampes = 0; // the cards keep these materials
            Shader.SetGlobalVector(Id.CubeC, Vector4.zero); Shader.SetGlobalFloat(Id.InfoOn, 0f);
        }

        void Rayonner(Vector3 oeil, Niveau q)
        {
            if (q.Rayons == 0 || rebond <= 0f && q.Cubes == 0 || sondes == null || infosShader == null || !SystemInfo.supportsComputeShaders || _objets.Count == 0) { Shader.SetGlobalVector(Id.CubeC, Vector4.zero); return; }
            if (Application.isPlaying && _imageSonde == Time.frameCount) return; _imageSonde = Time.frameCount;
            if (_cubes == null || !_cubes.IsCreated())
            {
                Jeter(ref _cubes); Jeter(ref _cubesNeufs); Jeter(ref _petite); _cubes = Volume3D(128, 64, 128, GraphicsFormat.R8G8B8A8_UNorm, FilterMode.Point, "Lumo cubes"); _cubesNeufs = Volume3D(128, 64, 128, GraphicsFormat.R8G8B8A8_UNorm, FilterMode.Point, "Lumo cubes neufs"); _petite = Toile(256, 256, 1, GraphicsFormat.R8_UNorm, false, "Lumo petite");
                for (int i = 0; i < 2; i++) { Jeter(ref _sA[i]); Jeter(ref _sB[i]); _sA[i] = Volume3D(32, 16, 32, GraphicsFormat.R16G16B16A16_SFloat, FilterMode.Bilinear, "Lumo sondes A"); _sB[i] = Volume3D(32, 16, 32, GraphicsFormat.R16G16B16A16_SFloat, FilterMode.Bilinear, "Lumo sondes B"); }
                _cubesPrets = _enCours = false; _sondesNeuves = true;
            }
            Vector3 ecart = oeil - _centre; bool bouge = Mathf.Max(Mathf.Abs(ecart.x), Mathf.Max(Mathf.Abs(ecart.y), Mathf.Abs(ecart.z))) > PasBoite;
            if (!_enCours && (!_cubesPrets || bouge || _cubesPerime))
            {
                _centreNeuf = new Vector3(Mathf.Round(oeil.x / PasBoite), Mathf.Round(oeil.y / PasBoite), Mathf.Round(oeil.z / PasBoite)) * PasBoite; _enCours = true; _cubesPerime = false; _ouCube = 0; _aCuber = _objets;
                _cmd.Clear(); _cmd.SetComputeTextureParam(sondes, 0, "_W", _cubesNeufs); _cmd.DispatchCompute(sondes, 0, 32, 16, 32); Graphics.ExecuteCommandBuffer(_cmd);
            }
            if (_enCours) Cuber(!Application.isPlaying || !_cubesPrets ? int.MaxValue : 140);
            if (!_cubesPrets) { Shader.SetGlobalVector(Id.CubeC, Vector4.zero); return; }
            Shader.SetGlobalVector(Id.CubeC, new Vector4(_centre.x, _centre.y, _centre.z, Cube)); Shader.SetGlobalTexture(Id.Cubes, _cubes);
            int a = _cote, b = 1 - _cote; var rot = Matrix4x4.Rotate(Quaternion.Euler(_tour * 137.51f % 360f, _tour * 97.13f % 360f, _tour * 61.79f % 360f)); _cmd.Clear();
            _cmd.SetComputeVectorParam(sondes, "_SondeAvant", new Vector4(_centreSondes.x, _centreSondes.y, _centreSondes.z, _sondesNeuves ? 1f : 0f)); _cmd.SetComputeVectorParam(sondes, "_SondeTour", new Vector4(q.Rayons, q.UneSur, _tour % 4096, Application.isPlaying ? (q.Rayons < 8 ? 0.02f : 0.03f) * q.UneSur : 0.15f));
            _cmd.SetComputeVectorParam(sondes, "_SondeR0", rot.GetRow(0)); _cmd.SetComputeVectorParam(sondes, "_SondeR1", rot.GetRow(1)); _cmd.SetComputeVectorParam(sondes, "_SondeR2", rot.GetRow(2));
            _cmd.SetComputeTextureParam(sondes, 1, "_LumoCubes", _cubes); _cmd.SetComputeTextureParam(sondes, 1, "_LumoSondeA", _sA[a]); _cmd.SetComputeTextureParam(sondes, 1, "_LumoSondeB", _sB[a]); _cmd.SetComputeTextureParam(sondes, 1, "_SondeA", _sA[b]); _cmd.SetComputeTextureParam(sondes, 1, "_SondeB", _sB[b]);
            _cmd.SetComputeTextureParam(sondes, 1, "_Loin", _loin.Rt); _cmd.SetComputeTextureParam(sondes, 1, "_Toit", _toit.Rt); _cmd.SetComputeVectorParam(sondes, Id.CubeC, new Vector4(_centre.x, _centre.y, _centre.z, Cube));
            foreach (var (n, v) in _pourSondes) _cmd.SetComputeVectorParam(sondes, n, v); _cmd.SetComputeMatrixParam(sondes, Id.VersLoin, _loin.Vers); _cmd.SetComputeMatrixParam(sondes, Id.VersToit, _toit.Vers);
            _cmd.DispatchCompute(sondes, 1, 8, 4, 8); Graphics.ExecuteCommandBuffer(_cmd); _centreSondes = _centre; _sondesNeuves = false; _cote = b; _tour++;
            Shader.SetGlobalTexture(Id.SondeA, _sA[b]); Shader.SetGlobalTexture(Id.SondeB, _sB[b]);
        }
        readonly List<(int, Vector4)> _pourSondes = new List<(int, Vector4)>();

        // Builds the box of cubes little by little, then swaps it at once.
        void Cuber(int max)
        {
            var boite = new Bounds(_centreNeuf, new Vector3(128, 64, 128) * Cube); _cmd.Clear(); _cmd.SetRenderTarget(_petite); _cmd.SetRandomWriteTarget(1, _cubesNeufs); _cmd.SetGlobalVector(Id.CubeV, new Vector4(_centreNeuf.x, _centreNeuf.y, _centreNeuf.z, Cube)); int n = 0;
            for (; _ouCube < _aCuber.Count && n < max; _ouCube++)
            {
                var o = _aCuber[_ouCube]; if (o.I == null || o.Grand < Cube * 0.25f || !boite.Intersects(new Bounds(o.C, o.E * 2f)) || o.R == null || !o.R.enabled || !o.R.gameObject.activeInHierarchy) continue;
                for (int i = 0; i < o.I.Length; i++) if (o.I[i] != null) { _cmd.DrawRenderer(o.R, o.I[i].M, i, 1); n++; }
            }
            _cmd.ClearRandomWriteTargets(); Graphics.ExecuteCommandBuffer(_cmd); if (_ouCube < _aCuber.Count) return;
            _enCours = false; _cubesPrets = true; _centre = _centreNeuf; (_cubes, _cubesNeufs) = (_cubesNeufs, _cubes); _aCuber = null;
        }
    }
}
