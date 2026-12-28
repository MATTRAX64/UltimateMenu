// MC LUMO for Gorilla Tag. The same file is used in Unity and in the UltimateMenu mod.
#nullable disable
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Lumo
{
    [ExecuteAlways]
    public partial class LumoMoteur : MonoBehaviour
    {
        [Header("Mode : 0 = Optimisation, 1 = Moyen, 2 = Max")]
        [Range(0, 3)] public int qualite = 2; // low, medium, high, ultra
        [Header("Heure (0 = nuit, 1 = lever, 4 = midi, 7 = coucher)")]
        [Range(0f, 9.99f)] public float heure = 3f;
        [Range(0.1f, 10f), Tooltip("Secondes pour glisser vers une nouvelle heure")] public float fondu = 2.5f;
        [Header("Soleil et ombres")]
        [Range(0f, 1.5f)] public float forceSoleil = 1f;
        [Range(0f, 1.5f)] public float forceOmbres = 1f;
        [Range(0.2f, 3f), Tooltip("Bord des ombres : net ou flou")] public float douceur = 1f;

        [Header("Ray tracing")]
        [Range(0f, 3f), Tooltip("La lumiere rebondit et prend la couleur des murs")] public float rebond = 1f;
        [Range(0f, 3f), Tooltip("Lampes, cristaux et lave eclairent autour d'eux")] public float lampes = 1f;
        [Range(0f, 1.5f), Tooltip("Assombrit les coins et le dessous des objets")] public float coinsSombres = 1f;
        [Range(0f, 2f), Tooltip("Donne du relief aux textures (mode Max)")] public float relief = 1f;

        [Header("Miroirs")]
        [Range(0f, 2f), Tooltip("Glace, metal, verre et carrelage refletent")] public float miroirs = 1f;
        [Range(0f, 1f), Tooltip("Le sol reflete comme un miroir. Dehors sous la pluie il est deja a 0.2")] public float solMiroir = 0f;
        [Range(0f, 2f), Tooltip("Reflet leger dans les vitres : tu te vois un peu dedans")] public float vitres = 1f;

        [Header("Ciel")]
        public bool ciel = true;
        public Color teinteCiel = Color.white;
        [Range(0f, 500f), Tooltip("138 = juste sous la map des nuages ; tres bas : les nuages touchent la map")] public float hauteurNuages = 138f; [HideInInspector] public int versionReglages;
        [Range(0f, 2f)] public float quantiteNuages = 1f;
        [Range(0.2f, 2f)] public float tailleNuages = 0.5f;
        [Range(0f, 10f)] public float vitesseNuages = 1f;
        [Range(0f, 1.5f), Tooltip("Ombre des nuages sur la map")] public float ombreNuages = 0.7f;

        [Header("Meteo")]
        [Range(0f, 1f), Tooltip("La pluie tombe, le ciel devient gris et le sol brille")] public float pluie = 0f;
        [Range(0f, 1f), Tooltip("La neige tombe")] public float neige = 0f;
        [Range(0f, 1.5f), Tooltip("Pluie et neige : 0 = aucune goutte, 1 = normal, 1.5 = beaucoup")] public float particules = 1f;

        [Header("Air et fog")]
        [Range(0f, 3f), Tooltip("Rayons du soleil dans l'air")] public float rayons = 1f;
        [Range(0f, 3f), Tooltip("Fog leger au loin")] public float brume = 1f;
        [Range(0f, 3f), Tooltip("Fog dans les maisons et a l'ombre, quand tu es dehors")] public float fogOmbre = 1f;
        [Range(0f, 3f), Tooltip("Fog dehors, quand tu es dans une maison ou a l'ombre")] public float fogDehors = 1f;

        [Header("Eau")]
        public bool eau = true;
        [Range(0f, 3f)] public float vagues = 1f;
        [Range(0.3f, 4f), Tooltip("Plus c'est haut, plus on voit le fond")] public float clarteEau = 1f;
        [Range(0f, 1.5f)] public float reflets = 1f;
        [Range(0f, 2f), Tooltip("Effet quand la tete est sous l'eau")] public float sousEau = 1f;

        [Header("Effets d'image : au milieu, rien ne change")]
        [Tooltip("Allume ou eteint tous les effets d'image")] public bool couleurs = true;
        [Range(-1f, 1f), Tooltip("Plus sombre ou plus lumineux")] public float luminosite = 0f;
        [Range(0f, 2f), Tooltip("0 = noir et blanc, 1 = normal, 2 = tres colore")] public float eclat = 1f;
        [Range(0f, 2f)] public float contraste = 1f;
        [Range(-1f, 1f), Tooltip("Froid (bleu) ou chaud (orange)")] public float chaleur = 0f;
        [Range(0f, 2f), Tooltip("Ce qui brille deborde un peu")] public float lueur = 0f;
        [Range(0f, 1f), Tooltip("Floute tout : la map, les textes et les interfaces")] public float flou = 0f;
        [Range(0f, 1f), Tooltip("Assombrit le tour de l'image")] public float bordsSombres = 0f;

        [HideInInspector] public Shader ombre, lumiere, cielShader, airShader, eauShader, nuagesShader, refletsShader, sousEauShader, infosShader, vitreShader, meteoShader, effetsShader; [HideInInspector] public ComputeShader sondes; [HideInInspector] public Texture2D nuages;
        [Tooltip("L'image de la lune (celle de Gorilla Tag). Tu peux mettre une autre image ronde.")] public Texture2D imageLune;
        [HideInInspector] public int essai; // debug views: 1 = sun/sky, 2 = normals, 3 = positions, 4 = relief, 5 = colors, 6 = shine/metal/lamp, 7 = bounced light, 8 = cubes, 9 = dark corners

        public static LumoMoteur Actif { get; private set; }
        // The settings that the "Send to my game" button gives to the mod.
        public static readonly string[] Reglages = { "fondu", "forceSoleil", "forceOmbres", "douceur", "rebond", "lampes", "coinsSombres", "relief", "miroirs", "solMiroir", "vitres", "ciel", "teinteCiel", "particules", "hauteurNuages", "quantiteNuages", "tailleNuages", "vitesseNuages", "ombreNuages", "rayons", "brume", "fogOmbre", "fogDehors", "eau", "vagues", "clarteEau", "reflets", "sousEau", "couleurs", "lueur", "luminosite", "eclat", "contraste", "chaleur", "flou", "bordsSombres" };

        const float Profondeur = 400f, DemiPres = 18f, DemiLoin = 110f, DemiToit = 110f;
        sealed class Carte { public RenderTexture Rt; public Vector3 Centre, Dir; public bool Prete, Perime; public Matrix4x4 Vers, Vue, Proj; public float Demi; public int Taille; }
        readonly Carte _pres = new Carte(), _loin = new Carte(), _toit = new Carte(), _vie = new Carte(), _verre = new Carte(); // verre = glass roofs: light passes, rain does not
        readonly List<Renderer> _verriere = new List<Renderer>(); bool _verreNeuf, _verreOn; static readonly int IdVerre = Shader.PropertyToID("_LumoVerre"), IdVerreOn = Shader.PropertyToID("_LumoVerreOn");
        // What is known about an object is remembered: almost nothing is asked to Unity again each frame.
        sealed class Objet
        {
            public Renderer R; public Material[] M; public Info[] I; public bool Speciale, Peint, Plat, Feu; public Vector3 C, E; public float Grand, Pres; public int Couche, Image = -1, Vu, Depuis;
            public void Mesurer() { var b = R.bounds; C = b.center; E = b.extents; Grand = E.magnitude; Couche = 1 << R.gameObject.layer; }
            public float Loin(Vector3 p) { float x = Mathf.Max(0f, Mathf.Abs(p.x - C.x) - E.x), y = Mathf.Max(0f, Mathf.Abs(p.y - C.y) - E.y), z = Mathf.Max(0f, Mathf.Abs(p.z - C.z) - E.z); return Mathf.Sqrt(x * x + y * y + z * z); }
            public bool La => R != null && R.enabled && !R.forceRenderingOff && R.gameObject.activeInHierarchy;
        }
        // Map objects are measured in turns (1 of 16 per frame), moving ones every frame when they are close.
        void Suivre(List<Objet> l, bool bougent, Vector3 oeil)
        {
            int im = Application.isPlaying ? Time.frameCount : _faux++; for (int k = 0; k < l.Count; k++) { var o = l[k]; if (o.Image == im || (k + im & 15) != 0 && !(bougent && o.Loin(oeil) < 25f)) continue; o.Image = im; if (o.R != null) o.Mesurer(); }
        }
        int _faux; int _imageSuivi = -1, _imageCouleurs = -1;
        List<Objet> _objets = new List<Objet>(), _vivants = new List<Objet>();
        public static System.Func<Renderer, bool> EstVivant; // the mod tells here what belongs to a player
        public static System.Func<Renderer, bool> SansRelief; // and here what is not part of the map (the mod's 3D objects): light and shadows yes, relief no
        sealed class Dome { public Renderer Jeu, Lumo; public Material[] Avant; public bool Infini; } // Infini = a ball that follows the player's head (space): hidden, our sky fills the background
        readonly List<Dome> _domes = new List<Dome>(), _eaux = new List<Dome>();
        List<MeshFilter> _bassins = new List<MeshFilter>(); // invisible water volumes of the game: tell if the head is under water
        readonly Dictionary<(Material, int), Material> _matOmbre = new Dictionary<(Material, int), Material>();
        Material _matPlein, _matLumiere, _matCiel, _matDome, _matAir, _matEau, _matNuages, _matReflets, _matSousEau; CommandBuffer _cmd; Mesh _carre; GameObject _go; MeshRenderer _rendu, _rCiel, _rAir, _rNuages, _rReflets, _rSousEau; DemandeProfondeur _demande;
        float _prochaineListe; Vector3 _soleil = Vector3.up;

        // Asks URP for a depth image before the transparent objects, without touching the game's settings.
        sealed class DemandeProfondeur : ScriptableRenderPass
        {
            public DemandeProfondeur() { renderPassEvent = RenderPassEvent.AfterRenderingOpaques; ConfigureInput(ScriptableRenderPassInput.Depth); }
            public void Demander(bool couleur) => ConfigureInput(couleur ? ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Color : ScriptableRenderPassInput.Depth);
            public override void RecordRenderGraph(RenderGraph g, ContextContainer c) { }
#pragma warning disable 618, 672
            public override void Execute(ScriptableRenderContext c, ref RenderingData d) { }
#pragma warning restore 618, 672
        }

        void OnEnable()
        {
            if (versionReglages < 3) { if (hauteurNuages == 380f) { hauteurNuages = 138f; if (tailleNuages == 1f) tailleNuages = 0.5f; } versionReglages = 3; } // old default value: the clouds passed above their map
            if (ombre == null) ombre = Shader.Find("Hidden/Lumo/Ombre");
            if (lumiere == null) lumiere = Shader.Find("Hidden/Lumo/Lumiere");
            if (cielShader == null) cielShader = Shader.Find("Hidden/Lumo/Ciel");
            if (airShader == null) airShader = Shader.Find("Hidden/Lumo/Air");
            if (eauShader == null) eauShader = Shader.Find("Hidden/Lumo/Eau");
            if (nuagesShader == null) nuagesShader = Shader.Find("Hidden/Lumo/Nuages");
            if (refletsShader == null) refletsShader = Shader.Find("Hidden/Lumo/Reflets");
            if (sousEauShader == null) sousEauShader = Shader.Find("Hidden/Lumo/SousEau");
            if (vitreShader == null) vitreShader = Shader.Find("Hidden/Lumo/Vitre");
            if (infosShader == null) infosShader = Shader.Find("Hidden/Lumo/Infos");
            if (meteoShader == null) meteoShader = Shader.Find("Hidden/Lumo/Meteo");
            if (effetsShader == null) effetsShader = Shader.Find("Hidden/Lumo/Effets");
#if UNITY_EDITOR
            if (imageLune == null) imageLune = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Lumo/Lune.png");
            if (sondes == null) sondes = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Lumo/Shaders/LumoSondes.compute");
#endif
            Actif = this; _demande = new DemandeProfondeur(); _cmd = new CommandBuffer { name = "Lumo ombres" }; _prochaineListe = 0f; _h = -1f; _imageCouleurs = _imageSuivi = -1;
            RenderPipelineManager.beginCameraRendering += Preparer; RenderPipelineManager.endCameraRendering += Finir;
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= Preparer; RenderPipelineManager.endCameraRendering -= Finir;
            EauDuJeu(false); Agrandir(); _verriere.Clear(); _verreNeuf = true; _verreOn = false; foreach (var c in new[] { _pres, _loin, _toit, _vie, _verre }) { if (c.Rt != null) { c.Rt.Release(); Detruire(c.Rt); } c.Rt = null; c.Prete = false; }
            JeterRayons(); JeterGlace(); JeterVitres(); foreach (var m in _matOmbre.Values) if (m != _matPlein) Detruire(m);
            _matOmbre.Clear(); _genres.Clear(); _objets.Clear(); _vivants.Clear(); _nObjets.Clear(); _nVivants.Clear(); _aVoir = null;
            foreach (var d in _domes) Rendre(d);
            foreach (var d in _eaux) Rendre(d);
            RendreCameras(); Jeter(ref _rondsRt); Jeter(ref _boulesRt); Detruire(_matEffets); _matEffets = null;
            _domes.Clear(); _eaux.Clear(); _bassins.Clear(); foreach (var m in new[] { _matDome, _matAir, _matEau, _matNuages, _matReflets, _matSousEau }) Detruire(m); _matDome = _matAir = _matEau = _matNuages = _matReflets = _matSousEau = null; Detruire(_matMeteo); Detruire(_matMachine); Detruire(_gouttes); _matMeteo = _matMachine = null; _gouttes = null; _rMeteo = null; Detruire(_matPlein); Detruire(_matLumiere); Detruire(_matCiel); Detruire(_carre); Detruire(_go); _matPlein = _matLumiere = _matCiel = null; _go = null;
            _cmd?.Release(); _cmd = null; Shader.SetGlobalVector(Id.Texel, Vector4.zero);
            if (Actif == this) Actif = null;
        }
        static void Detruire(Object o) { if (o != null) { if (Application.isPlaying) Destroy(o); else DestroyImmediate(o); } }

        // Call when the map changes: the list of shadow casters is rebuilt.
        public void Rafraichir() { _prochaineZone = 0f; _prochaineListe = 0f; _aVoir = null; _pres.Perime = _loin.Perime = _toit.Perime = _cubesPerime = true; }

        static class Id
        {
            public static readonly int Vue = Shader.PropertyToID("_LumoVue"), Texel = Shader.PropertyToID("_LumoTexel"), Taille = Shader.PropertyToID("_LumoOmbreTaille"), Soleil = Shader.PropertyToID("_LumoSoleil"),
                SoleilC = Shader.PropertyToID("_LumoSoleilC"), Astre = Shader.PropertyToID("_LumoAstre"), NuageS = Shader.PropertyToID("_LumoNuageS"), NuageC = Shader.PropertyToID("_LumoNuageC"), Nuages = Shader.PropertyToID("_LumoNuages"), Air = Shader.PropertyToID("_LumoAir"), Haut = Shader.PropertyToID("_LumoHaut"), Milieu = Shader.PropertyToID("_LumoMilieu"), Bas = Shader.PropertyToID("_LumoBas"), Lueur = Shader.PropertyToID("_LumoLueur"), Eau = Shader.PropertyToID("_LumoEau"), SousEau = Shader.PropertyToID("_LumoSousEau"), CielC = Shader.PropertyToID("_LumoCielC"), Reglage = Shader.PropertyToID("_LumoReglage"),
                Pres = Shader.PropertyToID("_LumoOmbrePres"), Loin = Shader.PropertyToID("_LumoOmbreLoin"), Toit = Shader.PropertyToID("_LumoToit"), Vie = Shader.PropertyToID("_LumoOmbreVie"), VieOn = Shader.PropertyToID("_LumoOmbreVie_On"),
                VersPres = Shader.PropertyToID("_LumoVersPres"), VersLoin = Shader.PropertyToID("_LumoVersLoin"), VersToit = Shader.PropertyToID("_LumoVersToit"),
                NuageT = Shader.PropertyToID("_LumoNuageT"), Pas = Shader.PropertyToID("_LumoPas"), Ray = Shader.PropertyToID("_LumoRay"), Plus = Shader.PropertyToID("_LumoPlus"), Gouts = Shader.PropertyToID("_LumoGouts"), InfoOn = Shader.PropertyToID("_LumoInfoOn"), InfoA = Shader.PropertyToID("_LumoInfoA"), InfoB = Shader.PropertyToID("_LumoInfoB"), SansBake = Shader.PropertyToID("_LumoSansBake"),
                Cubes = Shader.PropertyToID("_LumoCubes"), CubeC = Shader.PropertyToID("_LumoCubeC"), CubeV = Shader.PropertyToID("_LumoCubeV"), SondeA = Shader.PropertyToID("_LumoSondeA"), SondeB = Shader.PropertyToID("_LumoSondeB");
        }

        // ---------- sun ----------
        // One sun and one moon: the disc, its glow, the rays and the shadows all start from the same place.
        // Angle on the east -> west arc, one value per step of the day: 0 = morning horizon, 90 = overhead, 180 = evening horizon.
        static readonly float[] ArcSoleil = { -46f, 46f, 56f, 66f, 88f, 113f, 130f, 140f, 220f, 262f, 314f }; // never very low in full morning or evening: its shadows match the ones painted by the game
        static readonly float[] ArcLune = { 70f, 60f, 60f, 60f, 90f, 120f, 120f, 120f, 110f, 90f, 70f }; // the moon stays high, like the night light painted in the game
        static Vector3 SurArc(float angle)
        {
            float a = angle * Mathf.Deg2Rad; Vector3 est = Quaternion.Euler(0, 54f, 0) * Vector3.forward;
            return est * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a);
        }
        static float Lire(float[] t, float h) { int i = Mathf.Clamp(Mathf.FloorToInt(h), 0, 9); return Mathf.Lerp(t[i], t[i + 1], h - i); }
        public static Vector3 DirectionSoleil(float h) => SurArc(Lire(ArcSoleil, h));
        public static Vector3 DirectionLune(float h) => SurArc(Lire(ArcLune, h));
        // At the horizon the light stops a little higher: shadows would be endless otherwise.
        public static Vector3 DirectionLumiere(float h) => Nuit(h) ? DirectionLune(h) : SurArc(Mathf.Clamp(Lire(ArcSoleil, h), 20f, 160f));
        // 1 = full day, 0 = night; the light goes out for a moment when the sun gives way to the moon
        public static bool Nuit(float h) => h < 0.5f || h > 7.5f;

        static Vector3 Mix(Vector3 a, Vector3 b, float t) => Vector3.LerpUnclamped(a, b, Mathf.Clamp01(t));
        static float Pas(float a, float b, float x) { x = Mathf.Clamp01((x - a) / (b - a)); return x * x * (3f - 2f * x); }
        static float Clarte(Vector3 c) => Vector3.Dot(c, new Vector3(0.2126f, 0.7152f, 0.0722f));

        // Sky colors, step by step: top, middle, bottom, sun glow (4th value = glow strength), and share of day.
        struct Moment { public float H, Jour; public Vector3 Haut, Milieu, Bas; public Vector4 Lueur; }
        static Moment M(float h, float jour, float hr, float hv, float hb, float mr, float mv, float mb, float br, float bv, float bb, float lr, float lv, float lb, float lf) => new Moment { H = h, Jour = jour, Haut = new Vector3(hr, hv, hb), Milieu = new Vector3(mr, mv, mb), Bas = new Vector3(br, bv, bb), Lueur = new Vector4(lr, lv, lb, lf) };
        static readonly Moment[] Moments =
        {
            M(0.00f, 0.0f, .0035f, .0065f, .020f,  .007f, .012f, .031f,  .013f, .021f, .047f,  .10f, .06f, .10f, 0.0f),  // night
            M(0.45f, 0.1f, .010f, .021f, .075f,    .040f, .042f, .130f,  .200f, .120f, .160f,  .85f, .32f, .14f, 0.6f),  // first light
            M(1.00f, 0.6f, .060f, .095f, .340f,    .400f, .220f, .340f,  1.05f, .460f, .220f,  1.50f, .56f, .17f, 1.0f), // sunrise
            M(2.00f, 1.0f, .032f, .110f, .520f,    .190f, .260f, .640f,  .900f, .600f, .420f,  1.35f, .70f, .30f, 0.7f), // golden morning
            M(3.00f, 1.0f, .015f, .095f, .680f,    .040f, .190f, .860f,  .100f, .330f, 1.00f,  1.00f, .72f, .42f, 0.12f),// 10 am
            M(4.00f, 1.0f, .013f, .092f, .740f,    .036f, .180f, .880f,  .082f, .300f, 1.02f,  1.00f, .72f, .42f, 0.0f), // noon
            M(5.00f, 1.0f, .016f, .090f, .640f,    .060f, .190f, .780f,  .180f, .330f, .880f,  1.20f, .74f, .36f, 0.18f),// 3 pm
            M(6.00f, 0.9f, .048f, .076f, .360f,    .400f, .190f, .330f,  1.15f, .430f, .170f,  1.65f, .52f, .12f, 1.0f), // sunset
            M(7.00f, 0.4f, .022f, .029f, .150f,    .210f, .072f, .190f,  .820f, .210f, .110f,  1.45f, .33f, .07f, 1.0f), // last sun
            M(7.60f, 0.1f, .008f, .016f, .060f,    .032f, .030f, .095f,  .160f, .080f, .130f,  .50f, .16f, .09f, 0.6f),  // blue hour
            M(8.30f, 0.0f, .0035f, .0065f, .020f,  .007f, .012f, .031f,  .013f, .021f, .047f,  .10f, .06f, .10f, 0.0f),  // night
            M(10.0f, 0.0f, .0035f, .0065f, .020f,  .007f, .012f, .031f,  .013f, .021f, .047f,  .10f, .06f, .10f, 0.0f),
        };

        // The shown hour catches up with the wanted one, by the shortest way (9.5 -> 0.5 goes through midnight).
        float _h = -1f, _dernier, _vent, _direct; System.Func<float> _source; System.Func<bool> _pret;
        /// <summary>source = game hour; pret = does the game know the real hour yet? Until then the sun goes straight to its place.</summary>
        public void SuivreHeure(System.Func<float> source, System.Func<bool> pret = null) { _source = source; _pret = pret; }
        void Avancer()
        {
            if (_source != null) heure = Mathf.Clamp(_source(), 0f, 9.99f); Situer(); float but = Astre(_amb, heure);
            float t = Time.realtimeSinceStartup; if (t == _dernier) return; float dt = Mathf.Min(t - _dernier, 0.1f); _dernier = t; _vent = Mathf.Repeat(_vent + dt * 1.6f * vitesseNuages, 5632f);
            if (_pret != null && !_pret()) _direct = t + 4f; if (_h < 0f || !Application.isPlaying || t < _direct) { _h = but; _hJeu = heure; _part = 1f; return; }
            float k = 1f - Mathf.Exp(-dt / Mathf.Max(0.05f, fondu)); _h = Mathf.Repeat(_h + (Mathf.Repeat(but - _h + 5f, 10f) - 5f) * k, 10f); _hJeu = Mathf.Repeat(_hJeu + (Mathf.Repeat(heure - _hJeu + 5f, 10f) - 5f) * k, 10f); _part = Mathf.Min(1f, _part + dt / Mathf.Max(0.2f, fondu * 1.6f));
        }

        void Couleurs()
        {
            float heure = Mathf.Min(_h, 9.999f); bool nuit = Nuit(heure); _soleil = DirectionLumiere(heure); Peindre(heure);
            float midi = Pas(1.2f, 3.2f, heure) * Pas(6.6f, 4.8f, heure), force = (nuit ? 0.75f * (heure < 1f ? Pas(0.5f, 0.05f, heure) : Pas(7.5f, 8.2f, heure)) : Pas(0.5f, 1.1f, heure) * Pas(7.5f, 6.9f, heure)) * (1f - 0.80f * Couvert); // grey sky: almost no sharp shadows
            float noir = heure < 4f ? Pas(0.9f, 0.1f, heure) : Pas(7.1f, 7.9f, heure); // 0 = day, 1 = night, without a jump
            // MC LUMO colors at equal brightness: the light painted in the game already gives the power.
            Vector3 sc = Mix(Mix(new Vector3(2.6f, 1.05f, 0.38f), new Vector3(2.95f, 2.68f, 2.20f), midi), new Vector3(0.62f, 0.86f, 1.42f), noir), cc = Mix(Mix(new Vector3(0.44f, 0.38f, 0.54f), new Vector3(0.50f, 0.66f, 0.95f), midi), new Vector3(0.44f, 0.60f, 1.00f), noir);
            Vector3 doux = Mix(Vector3.one, cc / Clarte(cc), 0.5f) * 0.92f; // when the sun gives way to the moon: even light everywhere, so no shadow jumps
            sc *= Mathf.Lerp(Mathf.Lerp(1.30f, 1.42f, midi), 1.18f, noir) / Clarte(sc); cc *= Mathf.Lerp(Mathf.Lerp(0.66f, 0.56f, midi), 0.74f, noir) / Clarte(cc);
            sc = Vector3.Scale(Vector3.Min(Mix(doux, sc, force), Vector3.one * 2f), _ciLumiere); cc = Vector3.Scale(Mix(doux, cc, force), _ciLumiere); { Vector3 gris = Vector3.Lerp(Vector3.one, new Vector3(0.66f, 0.71f, 0.78f), Mathf.Clamp01(pluie + neige * 0.25f)); sc = Vector3.Scale(sc, gris); cc = Vector3.Scale(cc, gris); } // darker and colder in the rain
            Shader.SetGlobalVector(Id.Soleil, new Vector4(_soleil.x, _soleil.y, _soleil.z, nuit ? 0f : 1f));
            Shader.SetGlobalVector(Id.SoleilC, new Vector4(sc.x, sc.y, sc.z, force)); Shader.SetGlobalVector(Id.CielC, cc);
            // sky: the colors of the current map (LumoAmbiance)
            Vector3 teinte = new Vector3(teinteCiel.linear.r, teinteCiel.linear.g, teinteCiel.linear.b), ha = Vector3.Scale(_ciHaut, teinte);
            Shader.SetGlobalVector(Id.Haut, new Vector4(ha.x, ha.y, ha.z, _ciHaut.w)); Shader.SetGlobalVector(Id.Milieu, Vector3.Scale(_ciMilieu, teinte)); Shader.SetGlobalVector(Id.Bas, Vector3.Scale(_ciBas, teinte)); Shader.SetGlobalVector(Id.Lueur, _ciLueur); Shader.SetGlobalVector(IdEspace, _ciEspace);
            // sky: the visible sun and the light on the clouds
            Vector3 a = DirectionSoleil(heure), lune = DirectionLune(heure); Shader.SetGlobalTexture(IdImageLune, imageLune != null ? imageLune : Texture2D.whiteTexture); Shader.SetGlobalVector(IdLune, new Vector4(lune.x, lune.y, lune.z, Pas(-0.03f, -0.25f, a.y) * (1f - Mathf.Abs(_ciEspace.x)))); float m2 = Pas(0.02f, 0.45f, a.y);
            Vector3 ns = Mix(new Vector3(2.6f, 1.05f, 0.38f), new Vector3(2.95f, 2.68f, 2.28f), m2) * Pas(-0.12f, 0.12f, a.y) + new Vector3(0.17f, 0.25f, 0.44f) * Pas(-0.12f, -0.30f, a.y); ns *= 1f - 0.85f * Couvert;
            Vector3 na = Mix(new Vector3(0.34f, 0.32f, 0.42f), new Vector3(0.50f, 0.66f, 0.95f), m2) * Pas(-0.16f, 0.12f, a.y); na = Mix(na, Vector3.one * (Clarte(na) * 0.75f), Couvert * 0.8f) + new Vector3(0.032f, 0.045f, 0.080f); if (_ciPlus.x > 0f) { Vector3 pal = Mix(_ciMilieu * 1.1f + _ciBas * 0.55f, Vector3.one * (Clarte(_ciMilieu) + 0.05f), Couvert * 0.7f); na = Mix(na, pal, _ciPlus.x); ns = Mix(ns, Vector3.Scale(ns, new Vector3(0.42f, 0.40f, 0.38f)), _ciPlus.x); } // dark sky: the clouds take its colors
            Shader.SetGlobalVector(Id.Astre, new Vector4(a.x, a.y, a.z, Time.realtimeSinceStartup % 3600f));
            Shader.SetGlobalVector(Id.NuageS, new Vector4(ns.x, ns.y, ns.z, HauteurN)); Shader.SetGlobalVector(Id.NuageC, new Vector4(na.x, na.y, na.z, Couvert)); Shader.SetGlobalVector(IdMeteoT, new Vector4(PluieLoin, Mathf.Clamp01(particules), PluieVite, PluiePleine)); Shader.SetGlobalVector(IdMeteo, new Vector4(Pluie, Neige, Time.realtimeSinceStartup % 3600f, Couvert));
            Shader.SetGlobalTexture(Id.Nuages, nuages != null ? nuages : Texture2D.blackTexture);
            _pourSondes.Clear(); _pourSondes.Add((Id.Soleil, new Vector4(_soleil.x, _soleil.y, _soleil.z, nuit ? 0f : 1f))); _pourSondes.Add((Id.SoleilC, new Vector4(sc.x, sc.y, sc.z, force))); _pourSondes.Add((Id.NuageS, ns)); _pourSondes.Add((Id.NuageC, na));
            Shader.SetGlobalVector(Id.Reglage, new Vector4(forceSoleil, forceOmbres, douceur, Time.realtimeSinceStartup % 3600f));
        }

        // ---------- shadow casters ----------
        // The list is built little by little (a few hundred objects per frame), then swapped at once: no stutter.
        MeshRenderer[] _aVoir; SkinnedMeshRenderer[] _aVoirOs; int _ou, _ouOs, _tourListe; List<Objet> _nObjets = new List<Objet>(), _nVivants = new List<Objet>(); List<MeshFilter> _nBassins = new List<MeshFilter>();
        // One card per known object: when nothing changed, the previous answer is reused.
        sealed class Fiche { public Material Mat; public Transform Racine; public bool Allume, Vivant; public Objet O; public MeshFilter Bassin; public float Fin; public int Vu; }
        readonly Dictionary<int, Fiche> _fiches = new Dictionary<int, Fiche>(); readonly List<int> _parties = new List<int>(); Fiche _fiche;
        void Lister(bool toutDeSuite)
        {
            if (_aVoir == null)
            {
                if (Time.realtimeSinceStartup < _prochaineListe) return;
                _aVoir = FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None); _aVoirOs = null; _tourListe++;
                _ou = _ouOs = 0; _nObjets.Clear(); _nVivants.Clear(); _nBassins.Clear(); if (_infos.Count > Plafond) { JeterRayons(); _objets.Clear(); _vivants.Clear(); } if (!toutDeSuite) return;
            }
            int fin = toutDeSuite ? _aVoir.Length : Mathf.Min(_aVoir.Length, _ou + 350);
            for (; _ou < fin; _ou++) Regarder(_aVoir[_ou], false);
            if (_ou < _aVoir.Length) return;
            if (_aVoirOs == null) { _aVoirOs = FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None); if (!toutDeSuite) return; }
            fin = toutDeSuite ? _aVoirOs.Length : Mathf.Min(_aVoirOs.Length, _ouOs + 60); for (; _ouOs < fin; _ouOs++) Regarder(_aVoirOs[_ouOs], true);
            if (_ouOs < _aVoirOs.Length) return;
            (_objets, _nObjets) = (_nObjets, _objets); (_vivants, _nVivants) = (_nVivants, _vivants); (_bassins, _nBassins) = (_nBassins, _bassins);
            Trier(_domes); Trier(_eaux); if (_verriere.RemoveAll(v => v == null) > 0) _verreNeuf = true; _aVoir = null; _aVoirOs = null; _prochaineListe = Time.realtimeSinceStartup + (Application.isPlaying ? 6f : 10f);
            if (_fiches.Count > _objets.Count + _vivants.Count + 500) { _parties.Clear(); foreach (var x in _fiches) if (x.Value.Vu != _tourListe) _parties.Add(x.Key); foreach (int k in _parties) _fiches.Remove(k); }
            if (!Application.isPlaying) { _pres.Perime = _loin.Perime = _toit.Perime = _cubesPerime = true; return; }
            // Shadows are only redone when something changed near the player.
            int pres = 0, loin = 0, cubes = 0; foreach (var o in _objets) if (o.Depuis == _tourListe) Compter(o, ref pres, ref loin, ref cubes); foreach (var o in _nObjets) if (o.Vu != _tourListe) Compter(o, ref pres, ref loin, ref cubes);
            if (pres > 3) _pres.Perime = true; if (loin > 3) _loin.Perime = _toit.Perime = true; if (cubes > 3) _cubesPerime = true;
        }
        void Compter(Objet o, ref int pres, ref int loin, ref int cubes) { if (o.C.y - o.E.y > _oeilJoueur.y + 58f) return; float d = o.Loin(_oeilJoueur); if (d < 32f) pres++; if (d < 175f) loin++; if (d < 48f) cubes++; }

        void Regarder(Renderer r, bool os)
        {
            if (r == null) return; int id = r.GetInstanceID(); bool la = r.enabled; var mat = r.sharedMaterial; var racine = r.transform.root; float t = Time.realtimeSinceStartup;
            if (_fiches.TryGetValue(id, out var f) && Application.isPlaying && f.Allume == la && t < f.Fin && ReferenceEquals(f.Mat, mat) && ReferenceEquals(f.Racine, racine))
            {
                f.Vu = _tourListe; if (f.O != null) { if (f.O.Vu < _tourListe - 1) { f.O.Depuis = _tourListe; f.O.Mesurer(); } f.O.Vu = _tourListe; (f.Vivant ? _nVivants : _nObjets).Add(f.O); } else if (f.Bassin != null) _nBassins.Add(f.Bassin); return;
            }
            var avant = f?.O; if (f == null) _fiches[id] = f = new Fiche(); f.Mat = mat; f.Racine = racine; f.Allume = la; f.Vu = _tourListe; f.O = null; f.Bassin = null; f.Fin = t + 45f + (id & 31); _fiche = f;
            if (os) { if (la) Ajouter(_nVivants, r, true); } else Voir((MeshRenderer)r);
            _fiche = null; if (avant != null && f.O != null && avant.Vu >= _tourListe - 1) { f.O.Depuis = avant.Depuis; avant.Vu = _tourListe; } // the card is redone from time to time, but the object was already there
        }

        // What the player can grab or throw moves: its shadow is redone every frame and its texture stays flat.
        static bool Bouge(Renderer r) => r.GetComponentInParent<Rigidbody>() != null;

        void Voir(MeshRenderer r)
        {
            if (r == null || r.name.StartsWith("Lumo ")) return; var mat = r.sharedMaterial;
            if (EstEau(mat))
            {
                if (!r.enabled) { var f = r.GetComponent<MeshFilter>(); if (f != null && f.sharedMesh != null) { _nBassins.Add(f); if (_fiche != null) _fiche.Bassin = f; } }
                else if (r.bounds.size.x > 0.8f && !_eaux.Exists(d => d.Jeu == r)) _eaux.Add(new Dome { Jeu = r });
                return;
            }
            if (r.enabled && EstVitre(mat)) { if (!_verriere.Contains(r)) { _verriere.Add(r); _verreNeuf = true; } VoirVitre(r, mat); return; }
            if (!r.enabled || r.shadowCastingMode == ShadowCastingMode.ShadowsOnly || mat == _matDome || mat == _matEau) return;
            bool plafond = CielPlafond(r, mat) || EstCiel(mat) && Etale(r); if (plafond && !_verriere.Contains(r)) { _verriere.Add(r); _verreNeuf = true; } // the sky is painted on a ceiling there: the rain stops on it
            if (plafond || EstCiel(mat) || CielPeint(r, mat)) { if (!_domes.Exists(d => d.Jeu == r)) _domes.Add(new Dome { Jeu = r, Infini = mat.shader.name.Contains("InfiniteStereo") }); return; }
            Vector3 t = r.bounds.size; if (Mathf.Max(t.x, t.z) > 900f || t.sqrMagnitude < 0.0004f) return;
            bool vie = EstVivant != null && EstVivant(r), plat = vie || SansRelief != null && SansRelief(r) || Bouge(r); Ajouter(vie || plat && t.sqrMagnitude < 64f ? _nVivants : _nObjets, r, plat);
        }

        // Replaces the game's dome with ours: same shape, so it still hides the maps next door.
        void Remplacer(Dome d, Material mat)
        {
            if (d.Infini) { d.Jeu.forceRenderingOff = true; return; }
            if (d.Avant != null && mat != null && d.Jeu.sharedMaterial != mat) d.Avant = null; // the game put its sky back (it changes with the hour): put ours again
            if (d.Lumo != null || d.Avant != null || mat == null) return;
            if (d.Jeu.isPartOfStaticBatch) { d.Avant = d.Jeu.sharedMaterials; var m = new Material[d.Avant.Length]; for (int i = 0; i < m.Length; i++) m[i] = mat; d.Jeu.sharedMaterials = m; return; }
            var f = d.Jeu.GetComponent<MeshFilter>(); if (f == null || f.sharedMesh == null) return;
            d.Lumo = Ecran("Objet", mat, d.Jeu.transform, f.sharedMesh); d.Jeu.forceRenderingOff = true;
        }
        static void Trier(List<Dome> l) { for (int i = l.Count - 1; i >= 0; i--) if (l[i].Jeu == null) { Rendre(l[i]); l.RemoveAt(i); } }
        static void Rendre(Dome d)
        {
            if (d.Lumo != null) Detruire(d.Lumo.gameObject); d.Lumo = null;
            if (d.Jeu != null) { d.Jeu.forceRenderingOff = false; if (d.Avant != null) d.Jeu.sharedMaterials = d.Avant; } d.Avant = null;
        }

        // The box around a water volume also covers dry places (tunnels, rooms): count the volume walls above the head.
        static readonly Dictionary<Mesh, (Vector3[] V, int[] T)> _formes = new Dictionary<Mesh, (Vector3[] V, int[] T)>();
        static bool DansBassin(MeshFilter f, Vector3 tete, out float haut)
        {
            haut = 0f; var me = f.sharedMesh; if (me == null || !me.isReadable || me.name.StartsWith("Combined Mesh")) return false; var tr = f.transform; Vector3 p = tr.InverseTransformPoint(tete); if (!me.bounds.Contains(p)) return false;
            if (!_formes.TryGetValue(me, out var o)) { if (_formes.Count > 60) _formes.Clear(); _formes[me] = o = (me.vertices, me.triangles); }
            Vector3 d = tr.InverseTransformVector(Vector3.up); int dessus = 0, dessous = 0; float loin = 0f;
            for (int i = 0; i + 2 < o.T.Length; i += 3)
            {
                Vector3 a = o.V[o.T[i]], e1 = o.V[o.T[i + 1]] - a, e2 = o.V[o.T[i + 2]] - a, h = Vector3.Cross(d, e2); float det = Vector3.Dot(e1, h); if (Mathf.Abs(det) < 1e-12f) continue; float inv = 1f / det; Vector3 s = p - a; float u = Vector3.Dot(s, h) * inv; if (u < 0f || u > 1f) continue;
                Vector3 q = Vector3.Cross(s, e1); float v = Vector3.Dot(d, q) * inv; if (v < 0f || u + v > 1f) continue; float t = Vector3.Dot(e2, q) * inv; if (t > 0f) { dessus++; loin = Mathf.Max(loin, t); } else dessous++;
            }
            if ((dessus & 1) == 0 && !(dessus == 0 && (dessous & 1) == 1)) return false; haut = dessus > 0 ? tete.y + loin : tr.TransformPoint(new Vector3(p.x, me.bounds.max.y, p.z)).y; return true;
        }

        static bool EstEau(Material m) { if (m == null || m.shader == null) return false; string n = m.name, s = m.shader.name; return (s.Contains("WaterSurface") || n.Contains("WaterSurface") || n.Contains("City_Water")) && !n.Contains("Lava") && !n.Contains("Bubble") && !s.StartsWith("Hidden/Lumo"); }

        // The game's sky (the one that follows the hour): hidden when ours is on.
        static bool EstCiel(Material m) { if (m == null || m.shader == null) return false; string n = m.shader.name; return n == "GorillaMap/Ciel" || (n.Contains("DayNightLerpSky") || n.Contains("GTSkybox")) && !n.Contains("Portal"); }

        // A sky ball painted with a plain material (skatepark, night city, space): the real sky takes its place.
        static bool CielPeint(Renderer r, Material m)
        {
            if (m == null || m.shader == null) return false; Vector3 t = r.bounds.size; if (Mathf.Max(t.x, t.z) < 90f) return false; if (m.shader.name.StartsWith("Hidden/Lumo")) return false; string n = (r.name + " " + m.name).ToLowerInvariant();
            return n.Contains("sky") && !n.Contains("skyjungle") && !n.Contains("skylight") && !n.Contains("nausea") || !n.Contains("cloudsdome") && Mathf.Min(t.x, Mathf.Min(t.y, t.z)) > 600f && m.renderQueue < 2900; // nothing else is this big in all three directions
        }

        // A sky painted on the ceiling of a room (mall, ranked arena): the real sky shows there, like through a window.
        static bool Etale(Renderer r) { Vector3 t = r.bounds.size; float l = Mathf.Max(t.x, t.z); return l > 12f && l < 150f && t.y < l * 0.35f; } // a small flat sky: a ceiling, not a ball around the map
        static bool CielPlafond(Renderer r, Material m) => m != null && m.shader != null && !m.shader.name.StartsWith("Hidden/Lumo") && (m.shader.name.Contains("PortalSky") || m.name.IndexOf("GMMSkybox", System.StringComparison.OrdinalIgnoreCase) >= 0 || r.name.StartsWith("GMMSkybox") || r.name.StartsWith("GMM_Architecture_Sky") || m.name.IndexOf("DomeScreen", System.StringComparison.OrdinalIgnoreCase) >= 0) && Mathf.Max(r.bounds.size.x, r.bounds.size.z) > 12f;

        void Ajouter(List<Objet> liste, Renderer r, bool plat)
        {
            var mats = r.sharedMaterials; var o = new Material[mats.Length]; bool un = false, feu = false;
            for (int i = 0; i < mats.Length; i++) { bool f = Genre(mats[i]) == 2; feu |= f; o[i] = f ? null : MatOmbre(mats[i], r); un |= f || o[i] != null; } // a flame casts no shadow
            if (!un) return; Info[] infos = null; bool speciale = false;
            if (Niveaux[Mathf.Clamp(qualite, 0, 3)].Infos > 0) { infos = new Info[mats.Length]; for (int i = 0; i < mats.Length; i++) if (o[i] != null || Genre(mats[i]) == 2) { infos[i] = Reconnaitre(mats[i], r); speciale |= infos[i] != null && infos[i].Speciale; } }
            var n = new Objet { R = r, M = o, I = infos, Speciale = speciale, Peint = Baignee(r, mats[0]), Plat = plat, Feu = feu && infos != null, Vu = _tourListe, Depuis = _tourListe }; n.Mesurer(); liste.Add(n); if (_fiche != null) { _fiche.O = n; _fiche.Vivant = liste == _nVivants; }
        }

        Material MatOmbre(Material m, Renderer r)
        {
            if (m == null || m.shader == null || m.renderQueue > 2500) return null;
            int source = m.renderQueue >= 2450 || m.IsKeywordEnabled("_ALPHATEST_ON") ? Source(m, r) : 0; if (_matOmbre.TryGetValue((m, source), out var o)) return o;
            string nom = m.shader.name;
            if (nom.Contains("Sky") || nom.Contains("Cloud") || nom.Contains("Ciel") || nom.StartsWith("TextMeshPro") || nom.Contains("Texte")) o = null;
            else if ((m.IsKeywordEnabled("_ALPHATEST_ON") || m.renderQueue >= 2450) && m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null)
            {
                o = new Material(ombre) { hideFlags = HideFlags.HideAndDontSave }; o.SetTexture("_BaseMap", m.GetTexture("_BaseMap"));
                o.SetTextureScale("_BaseMap", m.GetTextureScale("_BaseMap")); o.SetTextureOffset("_BaseMap", m.GetTextureOffset("_BaseMap")); o.SetFloat("_Cutoff", m.HasProperty("_Cutoff") ? Mathf.Max(0.05f, m.GetFloat("_Cutoff")) : 0.5f);
            }
            else if ((m.IsKeywordEnabled("_ALPHATEST_ON") || m.renderQueue >= 2450) && m.IsKeywordEnabled("_USE_TEX_ARRAY_ATLAS") && m.HasProperty("_BaseMap_Atlas") && m.GetTexture("_BaseMap_Atlas") is Texture2DArray) // leaves and grids of the game
            {
                o = new Material(ombre) { hideFlags = HideFlags.HideAndDontSave }; o.CopyMatchingPropertiesFromMaterial(m); o.shaderKeywords = System.Array.Empty<string>();
                o.SetFloat("_Cutoff", m.HasProperty("_Cutoff") ? Mathf.Max(0.05f, m.GetFloat("_Cutoff")) : 0.5f); o.SetFloat("_LumoAtlas", 1f); o.SetFloat("_LumoTranche", source);
            }
            else o = Genre(m) == 1 ? new Material(ombre) { hideFlags = HideFlags.HideAndDontSave } : _matPlein;
            if (o != null && o != _matPlein && Genre(m) == 1) o.SetFloat("_LumoRecul", 0.3f); // it moves a little around its place: it must not shade itself
            return _matOmbre[(m, source)] = o;
        }

        // ---------- shadow maps: redone only when you move or when the sun moves ----------
        static void Preparer(Carte c, int taille)
        {
            if (c.Rt != null && c.Taille == taille && c.Rt.IsCreated()) return;
            if (c.Rt != null) { c.Rt.Release(); Detruire(c.Rt); }
            c.Rt = new RenderTexture(new RenderTextureDescriptor(taille, taille, GraphicsFormat.None, GraphicsFormat.D32_SFloat) { shadowSamplingMode = ShadowSamplingMode.RawDepth }) { name = "Lumo ombre", hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            c.Rt.Create(); c.Taille = taille; c.Prete = false;
        }

        // Returns true if the map was redrawn: only one per frame, to never slow down.
        bool Dessiner(Carte c, Vector3 oeil, Vector3 dir, float demi, int taille, float angle, bool attendre)
        {
            Preparer(c, taille); Vector3 ecart = oeil - c.Centre;
            if (c.Prete && (attendre || !c.Perime && Vector3.Angle(dir, c.Dir) < angle && ecart.sqrMagnitude < demi * demi * 0.04f)) return false;

            var rot = Quaternion.LookRotation(-dir, Mathf.Abs(dir.y) > 0.99f ? Vector3.forward : Vector3.up);
            float pas = 2f * demi / taille; Vector3 local = Quaternion.Inverse(rot) * oeil; // center snapped to the grid: shadows do not shake
            local.x = Mathf.Round(local.x / pas) * pas; local.y = Mathf.Round(local.y / pas) * pas; Vector3 centre = rot * local;
            c.Vue = Matrix4x4.TRS(centre + dir * Profondeur * 0.5f, rot, new Vector3(1, 1, -1)).inverse; c.Proj = Matrix4x4.Ortho(-demi, demi, -demi, demi, 0f, Profondeur);
            Remplir(c.Rt, c, _objets, demi, oeil.y + 55f);
            c.Centre = oeil; c.Dir = dir; c.Demi = demi; c.Vers = GL.GetGPUProjectionMatrix(c.Proj, false) * c.Vue; c.Prete = true; c.Perime = false; return true;
        }

        void Verriere(bool toit, float y)
        {
            if (Pluie + Neige <= 0.01f || _verriere.Count == 0) { _verreOn = false; Shader.SetGlobalFloat(IdVerreOn, 0f); return; }
            if (_verreOn && !toit && !_verreNeuf) return; Preparer(_verre, 1024); _verreNeuf = false; _verreOn = true;
            _cmd.Clear(); _cmd.SetRenderTarget(_verre.Rt); _cmd.ClearRenderTarget(true, false, Color.clear, 1f); _cmd.SetGlobalMatrix(Id.Vue, GL.GetGPUProjectionMatrix(_toit.Proj, true) * _toit.Vue);
            foreach (var r in _verriere)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue; var b = r.bounds; Vector3 q = _toit.Vue.MultiplyPoint3x4(b.center); float g = b.extents.magnitude; if (Mathf.Abs(q.x) - g > DemiToit || Mathf.Abs(q.y) - g > DemiToit || b.min.y > y + 150f) continue;
                for (int i = 0; i < r.sharedMaterials.Length; i++) _cmd.DrawRenderer(r, _matPlein, i, 0);
            }
            Graphics.ExecuteCommandBuffer(_cmd); Shader.SetGlobalTexture(IdVerre, _verre.Rt); Shader.SetGlobalFloat(IdVerreOn, 1f);
        }

        int Remplir(RenderTexture rt, Carte c, List<Objet> liste, float demi, float plafond)
        {
            _cmd.Clear(); _cmd.SetRenderTarget(rt); _cmd.ClearRenderTarget(true, false, Color.clear, 1f); _cmd.SetGlobalMatrix(Id.Vue, GL.GetGPUProjectionMatrix(c.Proj, true) * c.Vue); int n = 0;
            foreach (var o in liste)
            {
                Vector3 q = c.Vue.MultiplyPoint3x4(o.C); float r = o.Grand;
                if (Mathf.Abs(q.x) - r > demi || Mathf.Abs(q.y) - r > demi || o.C.y - o.E.y > plafond || o.E.y > 40f && Mathf.Max(o.E.x, o.E.z) < 12.5f || o.R == null || !o.R.enabled || !o.R.gameObject.activeInHierarchy) continue; // no shadow from the maps above, nor from the giant trunk: the game does not paint it either
                for (int i = 0; i < o.M.Length; i++) if (o.M[i] != null) { _cmd.DrawRenderer(o.R, o.M[i], i, 0); n++; }
            }
            Graphics.ExecuteCommandBuffer(_cmd); return n;
        }

        // ---------- rain and snow ----------
        float _meteo = 1f; public float MeteoIci => _meteo; // 0 = no sky here (cave, room, space) or above the clouds: no rain
        float Pluie => pluie * _meteo; float Neige => neige * _meteo;
        float Couvert => Mathf.Clamp01(Mathf.Max(Pluie, Neige * 0.55f)); // how grey the sky is
        const float PluieLoin = 20f, PluieVite = 24f, PluiePleine = 0.55f; // visible up to (m), speed (m/s), opacity (1 = full)
        const int Gouttes = 6000; static readonly int IdMeteo = Shader.PropertyToID("_LumoMeteo"), IdLune = Shader.PropertyToID("_LumoLune"), IdImageLune = Shader.PropertyToID("_LumoImageLune"), IdMeteoN = Shader.PropertyToID("_LumoMeteoN"), IdMeteoT = Shader.PropertyToID("_LumoMeteoT"); Material _matMeteo, _matMachine; public Material FloconsMachine => _matMachine; MeshRenderer _rMeteo; Mesh _gouttes;
        static Mesh FaireGouttes() // a single shape drawn at once: the graphics card makes the small flat images fall by itself
        {
            var rnd = new System.Random(7); var p = new Vector3[Gouttes * 4]; var u = new Vector2[Gouttes * 4]; var t = new int[Gouttes * 6];
            for (int i = 0; i < Gouttes; i++)
            {
                var h = new Vector3((float)rnd.NextDouble(), (float)rnd.NextDouble(), (float)rnd.NextDouble()); int a = i * 4, b = i * 6;
                for (int k = 0; k < 4; k++) { p[a + k] = h; u[a + k] = new Vector2(k == 1 || k == 2 ? 1 : 0, k > 1 ? 1 : 0); }
                t[b] = a; t[b + 1] = a + 2; t[b + 2] = a + 1; t[b + 3] = a; t[b + 4] = a + 3; t[b + 5] = a + 2;
            }
            return new Mesh { name = "Lumo gouttes", hideFlags = HideFlags.HideAndDontSave, vertices = p, uv = u, triangles = t, bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f) };
        }
        void Pleuvoir(Camera cam, bool cacher)
        {
            if (_rMeteo == null) return; bool oui = (Pluie + Neige) * particules > 0.01f && !cacher && essai == 0; _rMeteo.forceRenderingOff = !oui; if (!oui) return;
            if (_gouttes == null) { _gouttes = FaireGouttes(); _rMeteo.GetComponent<MeshFilter>().sharedMesh = _gouttes; }
            Vector3 o = cam.transform.position; Shader.SetGlobalVector(IdMeteoN, new Vector4(particules * (qualite == 0 ? 0.35f : 0.5f), o.x, o.y, o.z));
        }

        // Never add a component to a camera of the game or of the scene.
        static ScriptableRenderer Moteur(Camera cam, out UniversalAdditionalCameraData data) => cam.TryGetComponent(out data) ? data.scriptableRenderer : UniversalRenderPipeline.asset != null ? UniversalRenderPipeline.asset.scriptableRenderer : null;
        float _dernierePrincipale = -9f; bool _vieOn;

        // VR headset: prepares the materials for both eyes
        bool _stereo;
        void Stereo(bool oui)
        {
            if (oui == _stereo) return; _stereo = oui;
            foreach (var m in new[] { _matLumiere, _matCiel, _matDome, _matAir, _matEau, _matNuages, _matReflets, _matSousEau, _matMeteo, _matMachine, _matEffets }) if (m != null) { if (oui) m.EnableKeyword("UM_STEREO"); else m.DisableKeyword("UM_STEREO"); }
            foreach (var m in _matVitre.Values) if (oui) m.EnableKeyword("UM_STEREO"); else m.DisableKeyword("UM_STEREO");
        }

        // ---------- before each camera ----------
        public void Preparer(ScriptableRenderContext contexte, Camera cam)
        {
            if (cam != null && cam.cameraType == CameraType.Reflection) { if (_rendu != null) Moteur(cam, out _)?.EnqueuePass(_demande); return; } // same shadows, nothing to compute again
            if (cam == null || cam.cameraType == CameraType.Preview || lumiere == null || ombre == null) { Cacher(); return; }
            if (cam.TryGetComponent(out UniversalAdditionalCameraData dc) && dc.renderType == CameraRenderType.Overlay) { Cacher(); return; } // menu camera stacked on top
            Niveau q = Niveaux[Mathf.Clamp(qualite, 0, 3)]; if (_mode != qualite) { _mode = qualite; _prochaineListe = 0f; _aVoir = null; _objets.Clear(); _vivants.Clear(); JeterRayons(); } // new mode: rebuild the list
            Construire(); Role role = _refait ? _roleCourant : RoleDe(cam); bool glace = role == Role.Miroir, joueur = role == Role.Joueur, vue = joueur || role == Role.Ecran || role == Role.Film; Suivie suivie = role == Role.Miroir && _dansGlace ? null : Suivre(cam);
            if (role == Role.Rien) { Shader.SetGlobalVector(IdVitreF, Vector4.zero); Cacher(); return; }
            if (!glace) { if (!_refait) { _vuIci = 0f; if (vue) _vuIci = Vitrer(contexte, cam, q, suivie.Vitre, joueur, Application.isPlaying && (cam.stereoEnabled || role == Role.Ecran || qualite == 1)); } _courante = cam; _roleCourant = role; } // the mirror is drawn first
            if (glace && !_pres.Prete) { Cacher(); return; }
            bool pc = role == Role.Ecran && _dernierCasque > 0f && Time.realtimeSinceStartup - _dernierCasque < 0.5f && Application.isPlaying; if (pc) { q = Leger(q); if (!_refait) Reduire(cam); } else if (joueur && cam.stereoEnabled) q = Alleger(Casque(q), allege);
            _rendu.forceRenderingOff = false; Stereo(cam.stereoEnabled && UnityEngine.XR.XRSettings.stereoRenderingMode == UnityEngine.XR.XRSettings.StereoRenderingMode.SinglePassInstanced);
            Lister(!Application.isPlaying || _objets.Count == 0);
            if (!Application.isPlaying || _imageCouleurs != Time.frameCount) { _imageCouleurs = Time.frameCount; Avancer(); Couleurs(); MiroirDuSol(); Arrondir(); EauDuJeu(eau && sousEau > 0f && _eaux.Count > 0); }
            bool dedans = false, ouvert = false; // ouvert = this map has a sky. A cave has none: no sky or clouds in its holes.
            foreach (var d in _domes) { if (d.Jeu == null) continue; ouvert |= d.Jeu.enabled && d.Jeu.gameObject.activeInHierarchy; if (ciel) Remplacer(d, _matDome); else if (d.Infini || d.Lumo != null || d.Avant != null) Rendre(d); if (d.Lumo != null) { d.Lumo.enabled = d.Jeu.enabled; } dedans |= !d.Infini && d.Jeu.enabled && d.Jeu.gameObject.activeInHierarchy && d.Jeu.bounds.Contains(cam.transform.position); }
            if (_zone == null && _amb.SansCiel) ouvert = false; if (joueur) { float ici = !ouvert || _amb.SansCiel || _ciEspace.x > 0.5f ? 0f : ciel && QuantiteN > 0.02f ? Mathf.InverseLerp(HauteurN + 6f, HauteurN - 4f, cam.transform.position.y) : 1f; _meteo = Application.isPlaying ? Mathf.MoveTowards(_meteo, ici, Time.unscaledDeltaTime * 0.8f) : ici; } bool principale = joueur; if (joueur && cam.targetTexture == null) _dernierePrincipale = Time.realtimeSinceStartup; // only the player's camera moves the shadows
            _rCiel.forceRenderingOff = !ciel || dedans || !ouvert; _rAir.forceRenderingOff = _matAir == null || essai > 0 || rayons + brume + fogOmbre + fogDehors <= 0f;
            _rNuages.forceRenderingOff = _matNuages == null || !ciel || !ouvert || QuantiteN < 0.02f || essai > 0; _rReflets.forceRenderingOff = _matReflets == null || q.Reflets == 0 || essai > 0 && essai < 4 || essai == 9;
            foreach (var d in _eaux) { if (d.Jeu == null) continue; if (eau) Remplacer(d, _matEau); else if (d.Lumo != null || d.Avant != null) Rendre(d); if (d.Lumo != null) d.Lumo.enabled = d.Jeu.enabled; }
            _unique = vue && q.Demi > 0 && essai == 0 && _matLumiere != null && _matAir != null && _matDome != null && !Empilee(dc); bool reflechit = !_rReflets.forceRenderingOff; _matLumiere.SetVector(IdCielT, new Vector4(ciel && ouvert ? 1f : 0f, _rNuages.forceRenderingOff ? 0f : 1f, 0, 0));
            if (_unique) _rendu.forceRenderingOff = _rReflets.forceRenderingOff = _rNuages.forceRenderingOff = _rCiel.forceRenderingOff = true; Domer(cam, _unique); // everything is done in the single pass (PasseUnique)
            _demande.Demander(!_unique && (eau && _eaux.Count > 0 || q.Reflets > 0)); Vector4 sous = Vector4.zero;
            // In the game, the mod tells if the head is in water. Otherwise (Unity) look at the real shape of the volume.
            if (eau && (SurfaceEau == null || !joueur)) foreach (var f in _bassins) if (f != null && f.gameObject.activeInHierarchy && DansBassin(f, cam.transform.position, out float haut)) { sous = new Vector4(1f, haut, 0, 0); break; }
            if (eau && SurfaceEau != null) { float y = SurfaceEau(cam.transform.position); if (!float.IsNaN(y)) sous = new Vector4(1f, y, 0, 0); }
            sous.z = sousEau; if (sousEau <= 0f) sous.x = 0f; _rSousEau.forceRenderingOff = _matSousEau == null || q.Reflets == 0 || sous.x < 0.5f || essai > 0; if (sous.x > 0.5f && essai == 0) _rAir.forceRenderingOff = _matAir == null; if (glace) _rAir.forceRenderingOff = _rSousEau.forceRenderingOff = true; // from the mirror, the air would start behind the wall
            Shader.SetGlobalVector(Id.SousEau, sous); Shader.SetGlobalVector(Id.Eau, new Vector4(vagues, clarteEau, reflets, glace ? 0 : q.Eau)); Shader.SetGlobalVector(Id.Air, new Vector4(rayons, brume * _ciPlus.y, rayons + fogOmbre + fogDehors > 0f ? q.Air : 0, 90f)); Shader.SetGlobalVector(IdFog, new Vector4(fogOmbre * _ciPlus.y, fogDehors * _ciPlus.y, 0, 0));
            Shader.SetGlobalVector(Id.NuageT, new Vector4(_vent, TailleN, QuantiteN, q.NuageOmbre && ciel ? ombreNuages : 0f)); Shader.SetGlobalVector(Id.Pas, new Vector4(_dansGlace ? Mathf.Min(q.Nuages, 12) : q.Nuages, 0, glace ? 0 : q.Coins * (coinsSombres > 0f ? 1 : 0), glace ? 0 : q.Contact)); Shader.SetGlobalFloat(Id.Gouts, _dansGlace ? Mathf.Min(q.Gouts, 6) : q.Gouts);
            Shader.SetGlobalFloat(IdMiroirs, q.Miroirs); Shader.SetGlobalFloat(IdUltra, qualite > 2 && !glace ? 1f : 0f); Shader.SetGlobalVector(Id.Ray, new Vector4(glace ? 0 : q.Reflets, _dansGlace ? 0 : q.Cubes, rebond, miroirs)); Shader.SetGlobalVector(Id.Plus, new Vector4(solMiroir, lampes, coinsSombres, relief)); Pleuvoir(cam, glace || sous.x > 0.5f);
            _matLumiere.SetFloat("_LumoMelA", essai > 0 ? 1f : 2f); _matLumiere.SetFloat("_LumoMelB", essai > 0 ? 0f : 3f); Shader.SetGlobalFloat("_LumoEssai", essai);
            Vector3 oeil = cam.transform.position;
            if (principale)
            {
                if (!Application.isPlaying || _imageSuivi != Time.frameCount) { _imageSuivi = Time.frameCount; Suivre(_objets, false, oeil); Suivre(_vivants, true, oeil); }
                bool fait = Dessiner(_pres, oeil, _soleil, DemiPres, q.OmbrePres, 0.35f, false), neuve = fait;
                fait |= Dessiner(_loin, oeil, _soleil, DemiLoin, q.OmbreLoin, 0.8f, fait);
                Verriere(Dessiner(_toit, oeil, Vector3.up, DemiToit, 1024, 0.5f, fait), oeil.y);
                if (!q.Vie || _vivants.Count == 0) _vieOn = false;
                else if (neuve || !_vieOn || qualite >= 2 || !Application.isPlaying || (Time.frameCount & 1) == 0) { Preparer(_vie, 1024); _vieOn = Remplir(_vie.Rt, _pres, _vivants, DemiPres, oeil.y + 55f) > 0; }
            }
            // The maps move in steps, but the blend follows the player: the step is never seen.
            if (joueur) _oeilJoueur = oeil; Vector3 a = _pres.Vers.MultiplyPoint3x4(_oeilJoueur), l = _loin.Vers.MultiplyPoint3x4(_oeilJoueur), t = _toit.Vers.MultiplyPoint3x4(_oeilJoueur);
            Shader.SetGlobalVector(IdOeil, _oeilJoueur); Shader.SetGlobalVector(IdOeilC, new Vector4(a.x, a.y, l.x, l.y) * 0.5f + Vector4.one * 0.5f); Shader.SetGlobalVector(IdOeilT, new Vector4(t.x, t.y, 0, 0) * 0.5f + new Vector4(0.5f, 0.5f, 0, 0));
            if (_vie.Rt != null) Shader.SetGlobalTexture(Id.Vie, _vie.Rt); Shader.SetGlobalFloat(Id.VieOn, _vieOn ? 1f : 0f);
            Shader.SetGlobalTexture(Id.Pres, _pres.Rt); Shader.SetGlobalTexture(Id.Loin, _loin.Rt); Shader.SetGlobalTexture(Id.Toit, _toit.Rt);
            Shader.SetGlobalMatrix(Id.VersPres, _pres.Vers); Shader.SetGlobalMatrix(Id.VersLoin, _loin.Vers); Shader.SetGlobalMatrix(Id.VersToit, _toit.Vers);
            Shader.SetGlobalVector(Id.Taille, new Vector4(DemiPres, DemiLoin, DemiToit, Profondeur));
            Shader.SetGlobalVector(Id.Texel, new Vector4(2f * DemiPres / _pres.Taille, 2f * DemiLoin / _loin.Taille, 2f * DemiToit / 1024f, 1f));
            var film = cam.targetTexture; _lisse = cam.allowMSAA && (film != null ? film.antiAliasing : UniversalRenderPipeline.asset != null ? UniversalRenderPipeline.asset.msaaSampleCount : 1) > 1; Shader.SetGlobalFloat(IdBords, _lisse ? 1f : 0f); Shader.SetGlobalFloat(IdDemiOn, 0f); // antialiasing on?; the small image is not ready yet
            if (principale && !_refait) Rayonner(oeil, q);
            Shader.SetGlobalFloat(Id.InfoOn, 0f); if (vue && !_refait) { Dessins = 0; DessinerInfos(cam, q, _stereo); _infoPret = Dessins > 0 && q.Infos > 0; } // materials are painted right after the map (PasseInfos)
            Shader.SetGlobalVector(IdVitreF, new Vector4(glace ? 0f : _vuIci, vitres, 0, 0));
            ScriptableRenderer moteur = Moteur(cam, out _); if (_refait || moteur == null) return; moteur.EnqueuePass(_demande);
            if (_unique) { _passeTri.Mat = _matAir; _passeTri.Dome = _matDome; _passeTri.Forme = _carre; moteur.EnqueuePass(_passeTri); moteur.EnqueuePass(_passeGarde); }
            if (vue && _infoPret) { _passeInfos.Moteur = this; _passeInfos.Fond = _matAir; moteur.EnqueuePass(_passeInfos); }
            if (_lisse && _matAir != null && !_unique) { _passeBords.Mat = _matAir; _passeBords.Forme = _carre; moteur.EnqueuePass(_passeBords); }
            if (vue && q.Demi > 0) { _passeDemi.Taille = q.Demi; _passeDemi.Lumiere = _matLumiere; _passeDemi.Reflets = reflechit ? _matReflets : null; _passeDemi.Forme = _carre; moteur.EnqueuePass(_passeDemi); }
            bool marche = !_rAir.forceRenderingOff && (rayons + fogOmbre + fogDehors > 0f && q.Air > 0 || sous.x > 0.5f), melange = _unique && !_rAir.forceRenderingOff && sous.x < 0.5f; _matLumiere.SetFloat(IdVoile, !melange ? 0f : marche ? 2f : 1f); if (melange) _rAir.forceRenderingOff = true; // out of water, the air is mixed in the single pass
            if (marche) { _passeAir.Taille = vue && q.Demi > 0 ? Mathf.Max(q.Demi, 2) : 0; _passeAir.Mat = _matAir; _passeAir.Forme = _carre; moteur.EnqueuePass(_passeAir); }
            if (_unique) { _passeUnique.Mat = _matLumiere; _passeUnique.Forme = _carre; moteur.EnqueuePass(_passeUnique); }
            if (vue && Floute) { _matEffets.SetFloat(IdFlou, flou); _passeFlou.Mat = _matEffets; _passeFlou.Forme = _carre; moteur.EnqueuePass(_passeFlou); }
            if (role == Role.Film && Colore && Application.isPlaying) { suivie.Copie ??= new PasseBrute { S = suivie }; moteur.EnqueuePass(suivie.Copie); }
            if (vue && Colore) { ReglerCouleurs(); _passeCouleurs.Mat = _matEffets; _passeCouleurs.Forme = _carre; _passeCouleurs.Lueur = lueur > 0.004f; moteur.EnqueuePass(_passeCouleurs); }
        }

        // A map mirror was drawn while preparing the player's camera: put this camera's settings back.
        Vector3 _oeilJoueur; static readonly int IdCielT = Shader.PropertyToID("_LumoCielT"), IdEspace = Shader.PropertyToID("_LumoEspace"), IdVoile = Shader.PropertyToID("_LumoVoile"), IdMiroirs = Shader.PropertyToID("_LumoMiroirLoin"), IdUltra = Shader.PropertyToID("_LumoUltra"), IdOeil = Shader.PropertyToID("_LumoOeil"), IdOeilC = Shader.PropertyToID("_LumoOeilC"), IdOeilT = Shader.PropertyToID("_LumoOeilT"), IdFog = Shader.PropertyToID("_LumoFog");
        Camera _courante; Role _roleCourant; float _vuIci; bool _refait, _infoPret, _unique;
        void Finir(ScriptableRenderContext contexte, Camera cam)
        {
            if (_unique) Domer(cam, false); if (cam == _reduite) Agrandir(); if (cam == _courante) { _courante = null; return; }
            if (_courante != null && cam != null && Mirant(cam) == 1) Refaire(contexte);
        }
        // The sky dome: in the single pass only its distance is drawn, its color is computed with the rest.
        void Domer(Camera cam, bool cache)
        {
            _passeTri.Domes.Clear();
            foreach (var d in _domes)
            {
                if (d.Jeu == null) continue; if (d.Lumo != null) d.Lumo.forceRenderingOff = cache; if (!cache || !ciel || !d.Jeu.enabled || !d.Jeu.gameObject.activeInHierarchy) continue;
                if (d.Lumo != null) { if ((cam.cullingMask & 1 << d.Lumo.gameObject.layer) != 0 && d.Lumo.TryGetComponent(out MeshFilter f) && f.sharedMesh != null) _passeTri.Domes.Add((f.sharedMesh, d.Lumo.localToWorldMatrix, null)); }
                else if (d.Avant != null && (cam.cullingMask & 1 << d.Jeu.gameObject.layer) != 0) _passeTri.Domes.Add((null, Matrix4x4.identity, d.Jeu));
            }
        }
        void Refaire(ScriptableRenderContext contexte) { if (_dansGlace || _refait) return; _refait = true; try { Preparer(contexte, _courante); } finally { _refait = false; } }

        void Cacher() { if (_rendu == null) return; foreach (var r in _tous) r.forceRenderingOff = true; }
        MeshRenderer[] _tous;
        int _mode = -1;

        void Construire()
        {
            if (_matPlein == null) _matPlein = new Material(ombre) { hideFlags = HideFlags.HideAndDontSave };
            if (_matLumiere == null) _matLumiere = new Material(lumiere) { hideFlags = HideFlags.HideAndDontSave };
            if (_matCiel == null && cielShader != null) _matCiel = new Material(cielShader) { hideFlags = HideFlags.HideAndDontSave };
            if (_matDome == null && cielShader != null) { _matDome = new Material(cielShader) { hideFlags = HideFlags.HideAndDontSave }; _matDome.SetFloat("_Dome", 1f); }
            if (_matEau == null && eauShader != null) _matEau = new Material(eauShader) { hideFlags = HideFlags.HideAndDontSave };
            if (_matAir == null && airShader != null) _matAir = new Material(airShader) { hideFlags = HideFlags.HideAndDontSave };
            if (_matNuages == null && nuagesShader != null) _matNuages = new Material(nuagesShader) { hideFlags = HideFlags.HideAndDontSave };
            if (_matReflets == null && refletsShader != null) _matReflets = new Material(refletsShader) { hideFlags = HideFlags.HideAndDontSave };
            if (_matSousEau == null && sousEauShader != null) _matSousEau = new Material(sousEauShader) { hideFlags = HideFlags.HideAndDontSave };
            if (_matEffets == null && effetsShader != null) { _matEffets = new Material(effetsShader) { hideFlags = HideFlags.HideAndDontSave }; if (_stereo) _matEffets.EnableKeyword("UM_STEREO"); }
            if (_matMeteo == null && meteoShader != null) _matMeteo = new Material(meteoShader) { hideFlags = HideFlags.HideAndDontSave };
            if (_matMachine == null && meteoShader != null) { _matMachine = new Material(meteoShader) { hideFlags = HideFlags.HideAndDontSave }; _matMachine.EnableKeyword("LUMO_MACHINE"); if (_stereo) _matMachine.EnableKeyword("UM_STEREO"); }
            if (_go != null) return;
            _carre = new Mesh { name = "Lumo ecran", hideFlags = HideFlags.HideAndDontSave };
            _carre.vertices = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 1, 0), new Vector3(0, 1, 0) };
            _carre.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) }; _carre.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            _carre.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            _go = new GameObject("Lumo") { hideFlags = HideFlags.HideAndDontSave };
            _rCiel = Ecran("Ciel", _matCiel, _go.transform, _carre); _rendu = Ecran("Lumiere", _matLumiere, _go.transform, _carre); _rAir = Ecran("Air", _matAir, _go.transform, _carre);
            _rNuages = Ecran("Nuages", _matNuages, _go.transform, _carre); _rReflets = Ecran("Reflets", _matReflets, _go.transform, _carre); _rSousEau = Ecran("SousEau", _matSousEau, _go.transform, _carre); _rMeteo = Ecran("Meteo", _matMeteo, _go.transform, null); _tous = new[] { _rendu, _rCiel, _rAir, _rNuages, _rReflets, _rSousEau, _rMeteo };
        }

        // A large square in front of every camera (both headset eyes included)
        static MeshRenderer Ecran(string nom, Material m, Transform parent, Mesh forme)
        {
            var g = new GameObject("Lumo " + nom) { hideFlags = HideFlags.HideAndDontSave }; g.layer = parent.gameObject.layer; g.transform.SetParent(parent, false);
            g.AddComponent<MeshFilter>().sharedMesh = forme; var r = g.AddComponent<MeshRenderer>(); r.sharedMaterial = m; r.forceRenderingOff = m == null;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off; r.allowOcclusionWhenDynamic = false; return r;
        }
    }
}
