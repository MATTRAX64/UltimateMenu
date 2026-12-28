// The mood of each map: sky colors, sun or moon position, and clouds (height, amount, size).
// The mod tells which zone the player is in; in Unity it is the scene name.
using System.Collections.Generic;
using UnityEngine;
namespace Lumo
{
    public partial class LumoMoteur
    {
        sealed class Ambiance
        {
            public string Nom; public int Rang = 3;            // when two zones are open together, the highest rank wins
            public float Hauteur = 138f, Quantite = 1f, Taille = 1f; // clouds: base height (m), amount, size (1 = normal)
            public Vector2[] Astres;                           // game hour -> sun and moon hour; null = the same
            public Moment[] Ciel;                              // sky colors for each game hour; null = the MC LUMO ones
            public Vector3 Lumiere = Vector3.one; public float Air = 1f; // light tint on the map; haze and fog (1 = normal)
            public float Miroir = 0.30f;                       // floors of unknown material (concrete, dirt, wood...): how much they reflect (1 = the full "mirror floor" setting)
            public Vector4 Espace; public bool SansCiel;       // x = 1: space (stars everywhere, no moon), -1: heavy air (no sun or stars); yzw = nebula color; SansCiel = closed map (Unity)
        }
        static Vector2[] Fixe(float h) => new[] { new Vector2(0f, h), new Vector2(10f, h) };
        // The big city is always at dusk or at night: orange dawn, blue night with the moon, purple evening.
        static readonly Moment[] CielVille =
        {
            M(0.0f, 0.00f, .0045f, .0075f, .021f, .010f, .016f, .040f, .020f, .029f, .062f, .10f, .07f, .10f, 0.0f),
            M(0.5f, 0.35f, .010f, .013f, .030f,   .040f, .034f, .055f, .130f, .075f, .062f, .60f, .26f, .13f, 0.5f),
            M(1.2f, 0.85f, .040f, .038f, .062f,   .170f, .105f, .085f, .420f, .200f, .095f, .95f, .42f, .16f, 0.9f),
            M(2.4f, 0.85f, .036f, .036f, .062f,   .150f, .096f, .086f, .380f, .185f, .095f, .90f, .40f, .16f, 0.8f),
            M(3.1f, 0.00f, .0045f, .0085f, .025f, .011f, .018f, .046f, .024f, .036f, .078f, .10f, .07f, .10f, 0.0f),
            M(5.6f, 0.00f, .0045f, .0085f, .025f, .011f, .018f, .046f, .024f, .036f, .078f, .10f, .07f, .10f, 0.0f),
            M(6.3f, 0.80f, .034f, .030f, .068f,   .130f, .070f, .105f, .340f, .130f, .115f, .90f, .32f, .22f, 0.9f),
            M(7.2f, 0.50f, .020f, .019f, .050f,   .072f, .042f, .078f, .200f, .080f, .090f, .70f, .24f, .18f, 0.8f),
            M(8.1f, 0.00f, .0045f, .0075f, .021f, .010f, .016f, .040f, .020f, .029f, .062f, .10f, .07f, .10f, 0.0f),
            M(10f,  0.00f, .0045f, .0075f, .021f, .010f, .016f, .040f, .020f, .029f, .062f, .10f, .07f, .10f, 0.0f),
        };
        static readonly Vector2[] AstresVille = { new Vector2(0f, 9.5f), new Vector2(0.4f, 10.2f), new Vector2(1f, 10.75f), new Vector2(2.6f, 10.95f), new Vector2(3.0f, 8.7f), new Vector2(5.7f, 9.7f), new Vector2(6.2f, 6.95f), new Vector2(7.3f, 7.35f), new Vector2(8.1f, 8.6f), new Vector2(10f, 9.5f) };
        // The bayou: heavy air, brown and green, never a blue sky.
        static readonly Moment[] CielMarais =
        {
            M(0.0f, 0.10f, .0060f, .0075f, .0055f, .012f, .012f, .0080f, .018f, .013f, .0075f, .06f, .05f, .03f, 0.0f),
            M(1.0f, 0.55f, .048f, .026f, .015f,    .100f, .043f, .021f,  .165f, .060f, .026f,  .30f, .11f, .04f, 0.5f),
            M(2.4f, 0.55f, .044f, .027f, .016f,    .086f, .041f, .021f,  .140f, .056f, .026f,  .28f, .11f, .04f, 0.4f),
            M(3.3f, 0.60f, .044f, .046f, .030f,    .048f, .040f, .024f,  .050f, .033f, .019f,  .14f, .12f, .07f, 0.1f),
            M(5.4f, 0.60f, .044f, .046f, .030f,    .048f, .040f, .024f,  .050f, .033f, .019f,  .14f, .12f, .07f, 0.1f),
            M(6.3f, 0.45f, .026f, .013f, .014f,    .066f, .018f, .017f,  .115f, .023f, .020f,  .30f, .05f, .04f, 0.6f),
            M(7.3f, 0.30f, .018f, .010f, .010f,    .046f, .015f, .013f,  .080f, .019f, .015f,  .22f, .05f, .03f, 0.6f),
            M(8.2f, 0.10f, .0060f, .0075f, .0055f, .012f, .012f, .0080f, .018f, .013f, .0075f, .06f, .05f, .03f, 0.0f),
            M(10f,  0.10f, .0060f, .0075f, .0055f, .012f, .012f, .0080f, .018f, .013f, .0075f, .06f, .05f, .03f, 0.0f),
        };
        static readonly Moment[] CielEspace = { M(0f, 0f, .0012f, .0016f, .0030f, .0015f, .0022f, .0036f, .0020f, .0030f, .0042f, 0f, 0f, 0f, 0f), M(10f, 0f, .0012f, .0016f, .0030f, .0015f, .0022f, .0036f, .0020f, .0030f, .0042f, 0f, 0f, 0f, 0f) };
        static readonly Moment[] CielSkate = { M(0f, 0f, .0040f, .0070f, .026f, .0085f, .015f, .052f, .016f, .034f, .105f, 0f, 0f, 0f, 0f), M(10f, 0f, .0040f, .0070f, .026f, .0085f, .015f, .052f, .016f, .034f, .105f, 0f, 0f, 0f, 0f) };

        static readonly Ambiance Normale = new Ambiance { Nom = "jour" };
        static Dictionary<string, Ambiance> _table;
        static Dictionary<string, Ambiance> Table()
        {
            if (_table != null) return _table; _table = new Dictionary<string, Ambiance>(System.StringComparer.OrdinalIgnoreCase);
            void Pour(string noms, Ambiance a) { a.Nom = noms.Split(' ')[0]; foreach (var n in noms.Split(' ')) _table[n] = a; }
            _table["forest"] = _table["canyon"] = Normale;
            Pour("mall", new Ambiance { Miroir = 0.70f });                                                                             // tiles: a soft shine
            Pour("skyJungle", new Ambiance { Hauteur = 101f, Quantite = 1.55f, Taille = 1.7f });                                     // the map is in the sky: a sea of clouds below
            Pour("critters", new Ambiance { Hauteur = 62f, Quantite = 0.9f, Taille = 1.2f, Air = 0.55f });                                        // very low map: the clouds come down with it
            Pour("VIMExperience1 Rewind_2024-02_Forest", new Ambiance { Hauteur = 200f });
            Pour("VIMExperience4 VIMGravityRush_Cave", new Ambiance { Hauteur = 318f, Quantite = 1.5f, Taille = 1.6f });
            Pour("Metropolis", new Ambiance { Miroir = 0.35f, Rang = 2, Hauteur = 150f, Quantite = 0.8f, Taille = 1.4f, Astres = AstresVille, Ciel = CielVille });
            Pour("GTFC SilverbackStudios", new Ambiance { Rang = 2, Hauteur = 330f, Quantite = 0.8f, Taille = 1.8f, Astres = AstresVille, Ciel = CielVille }); // the city is at normal cloud height: they pass above the towers
            Pour("city arcade cityNoBuildings cityWithSkyJungle drill eventZone", new Ambiance { Miroir = 0.20f, Rang = 2, Quantite = 0.45f, Astres = Fixe(9.3f) });             // it is always night outside
            Pour("bayou", new Ambiance { Rang = 2, Hauteur = 120f, Quantite = 0.55f, Taille = 1.6f, Ciel = CielMarais, Astres = new[] { new Vector2(0f, 9.3f), new Vector2(1f, 9.9f), new Vector2(2.4f, 10.2f), new Vector2(4.5f, 9.0f), new Vector2(6.3f, 8.3f), new Vector2(7.3f, 8.5f), new Vector2(10f, 9.3f) }, Lumiere = new Vector3(1.24f, 1.0f, 0.70f), Espace = new Vector4(-1f, 0f, 0f, 0f) });
            Pour("hoverboard", new Ambiance { Miroir = 0.50f, Rang = 2, Hauteur = 110f, Quantite = 0.35f, Taille = 1.4f, Astres = Fixe(9.2f), Ciel = CielSkate });
            Pour("spaceMap", new Ambiance { Miroir = 0.60f, Rang = 2, Quantite = 0f, Astres = Fixe(9.4f), Ciel = CielEspace, Lumiere = new Vector3(1.22f, 1.0f, 0.82f), Espace = new Vector4(1f, .010f, .030f, .020f) });
            Pour("cave basement attic mines monkeBlocks monkeBlocksShared monkeBlocksFeaturedA monkeBlocksFeaturedB arena rotating ghostReactor ghostReactorTunnel ghostReactorDrill VIMExperience2 VIMBasementMaze VIMExperience3 VIMDig_Cave", new Ambiance { Rang = 1, SansCiel = true });
            return _table;
        }
        static Ambiance Trouver(string nom) => nom != null && Table().TryGetValue(nom, out var a) ? a : Normale;
        /// <summary>Picks between two open zones: the highest rank wins.</summary>
        public static int Rang(string zone) => Trouver(zone).Rang;

        System.Func<string> _zone; string _nomZone; Ambiance _amb; float _part = 1f, _prochaineZone, _hJeu = -1f;
        Vector4 _ciHaut, _ciLueur, _ciEspace, _avHaut, _avLueur, _avEspace; Vector3 _ciMilieu, _ciBas, _ciLumiere, _avMilieu, _avBas, _avLumiere; Vector2 _ciPlus, _avPlus; // Plus: share of the palette in the cloud color, haze
        Vector3 _nu, _avNu; // clouds: height, amount, size
        /// <summary>zone = the game zone the player is in (without it: the open scene name).</summary>
        public void SuivreMap(System.Func<string> zone) { _zone = zone; _prochaineZone = 0f; }
        void Situer()
        {
            float t = Time.realtimeSinceStartup; if (_amb != null && Application.isPlaying && t < _prochaineZone) return; _prochaineZone = t + 0.25f;
            string nom = _zone != null ? _zone() : UnityEngine.SceneManagement.SceneManager.GetActiveScene().name; if (_amb != null && (nom == _nomZone || nom == null)) return; _nomZone = nom;
            var a = Trouver(nom); if (a == _amb) return; bool premier = _amb == null; _amb = a; _part = premier ? 1f : 0f;
            _avHaut = _ciHaut; _avMilieu = _ciMilieu; _avBas = _ciBas; _avLueur = _ciLueur; _avPlus = _ciPlus; _avLumiere = _ciLumiere; _avEspace = _ciEspace; _avNu = _nu;
        }
        static float Astre(Ambiance a, float h)
        {
            var l = a.Astres; if (l == null) return h; int n = 0; while (n < l.Length - 2 && h >= l[n + 1].x) n++; return Mathf.Repeat(Mathf.Lerp(l[n].y, l[n + 1].y, Mathf.InverseLerp(l[n].x, l[n + 1].x, h)), 10f);
        }
        // Blends the sky colors of the map with the previous ones.
        void Peindre(float astre)
        {
            var l = _amb.Ciel ?? Moments; float h = _amb.Ciel != null ? Mathf.Min(_hJeu, 9.999f) : astre;
            int n = 0; while (n < l.Length - 2 && h >= l[n + 1].H) n++; Moment m0 = l[n], m1 = l[n + 1]; float q = Mathf.Clamp01((h - m0.H) / (m1.H - m0.H)); q = Mathf.Lerp(q, q * q * (3f - 2f * q), 0.6f);
            Vector3 ha = Mix(m0.Haut, m1.Haut, q); _ciHaut = new Vector4(ha.x, ha.y, ha.z, Mathf.Lerp(m0.Jour, m1.Jour, q)); _ciMilieu = Mix(m0.Milieu, m1.Milieu, q); _ciBas = Mix(m0.Bas, m1.Bas, q); _ciLueur = Vector4.Lerp(m0.Lueur, m1.Lueur, q);
            _ciPlus = new Vector2(_amb.Ciel != null ? 1f : 0f, _amb.Air); _ciLumiere = _amb.Lumiere; _ciEspace = _amb.Espace; Vector3 but = new Vector3(_amb.Hauteur, _amb.Quantite, _amb.Taille); if (_part >= 1f) { _nu = but; return; }
            float k = _part * _part * (3f - 2f * _part); _ciHaut = Vector4.Lerp(_avHaut, _ciHaut, k); _ciMilieu = Mix(_avMilieu, _ciMilieu, k); _ciBas = Mix(_avBas, _ciBas, k); _ciLueur = Vector4.Lerp(_avLueur, _ciLueur, k); _ciPlus = Vector2.Lerp(_avPlus, _ciPlus, k); _ciLumiere = Mix(_avLumiere, _ciLumiere, k); _ciEspace = Vector4.Lerp(_avEspace, _ciEspace, k);
            // Clouds never rise through the map: they fade out, change height, then come back.
            if (Mathf.Abs(but.x - _avNu.x) < 1f) _nu = Mix(_avNu, but, k); else _nu = _part < 0.5f ? new Vector3(_avNu.x, _avNu.y * (1f - 2f * _part), _avNu.z) : new Vector3(but.x, but.y * (2f * _part - 1f), but.z);
        }
        [HideInInspector] public float miroirMap = -1f; float _miroirSol = 0.3f; static readonly int IdMiroirSol = Shader.PropertyToID("_LumoMiroirSol"); // miroirMap: for tests (-1 = the map's own value)
        void MiroirDuSol() { float but = miroirMap >= 0f ? miroirMap : _amb != null ? _amb.Miroir : 0.3f; _miroirSol = Application.isPlaying ? Mathf.MoveTowards(_miroirSol, but, Time.unscaledDeltaTime * 0.5f) : but; Shader.SetGlobalFloat(IdMiroirSol, _miroirSol); }
        // How much of the sky is covered (blue channel of the texture): 0.335 = normal weather, 0.735 = grey sky, 1.04 = overcast.
        // Slider: 0 = none, 1 = the normal sky of the map and weather, 2 = full. It rises evenly between the three.
        float QuantiteN
        {
            get
            {
                float la = Mathf.Clamp01(_nu.y * 3f), gris = 1f - (1f - Couvert) * (1f - Couvert), plus = 1f - Mathf.Clamp01(_nu.y - 1f), carte = _nu.y <= 1f ? 0.335f * _nu.y : 0.335f + 0.40f * (1f - plus * plus);
                float milieu = Mathf.Lerp(carte, 0.735f * la, gris); return quantiteNuages <= 1f ? milieu * Mathf.Max(quantiteNuages, 0f) : Mathf.Lerp(milieu, Mathf.Max(milieu, Mathf.Lerp(0.87f, 1.04f, gris) * la), quantiteNuages - 1f);
            }
        }
        float TailleN => Mathf.Clamp(tailleNuages * _nu.z, 0.2f, 2f);
        float HauteurN => QuantiteN < 0.02f ? 9000f : _nu.x + hauteurNuages - 138f + 10.6f * (1f - tailleNuages); // no clouds: very far, nothing to compute
    }
}
