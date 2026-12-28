// The UltimateMenu Shaders page (MC LUMO engine): weather, look and image effects.

#region GorillaLumo
#nullable disable
namespace UltimateMenu
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Reflection;
    using Lumo;
    using UnityEngine;
    using UnityEngine.SceneManagement;

    // The engine is in Assets/Lumo/LumoMoteur.cs (same file as in the Unity project). Here: menu, settings, game time.
    public class GorillaLumo : MonoBehaviour
    {
        internal const string Title = "Lumo.Title";
        const string P = "MUM_Lumo_", Fichier = "lumo.bundle";

        // The image effects of GorillaFilter pause while MC LUMO does the work.
        internal static bool Allume { get; private set; }
        static GorillaLumo _moi;

        bool _inscrit, _rate;
        AssetBundle _bundle; GameObject _objet; LumoMoteur _moteur;

        // ---------- reglages ----------
        // One setting = one field of LumoMoteur (same name as in Unity).
        sealed class Reglage { public string Champ, Cle; public float Min, Max, Debut, V; public FieldInfo F; }
        static readonly List<Reglage> Tous = new List<Reglage>();
        static void R(string champ, string cle, float min, float max, float debut) => Tous.Add(new Reglage { Champ = champ, Cle = cle, Min = min, Max = max, Debut = debut, V = debut, F = typeof(LumoMoteur).GetField(champ) });
        // A menu slider sets one field, or multiplies several (x1 = default). To add one: one line.
        sealed class Curseur { public string Groupe, Cle, Format; public Reglage[] R; public float V = 1f; }
        static readonly List<Curseur> Curseurs = new List<Curseur>();
        const string Fois = "'x'0.0";
        static void C(string groupe, string cle, string format, string fr, string en, params string[] champs)
        {
            Curseurs.Add(new Curseur { Groupe = groupe, Cle = cle, Format = format, R = champs.Select(c => Tous.Find(r => r.Champ == c)).ToArray() }); I18n.Register("Lumo." + cle, fr, en);
        }
        int _onglet, _qualite; bool _visuel, _ciel, _eau, _fogOuvert; Color _teinte;

        void Awake()
        {
            _moi = this;
            RangerAncien();
            I18n.Register(Title, "UltimateMenu Shaders", "UltimateMenu Shaders");
            I18n.Register("Lumo.Tab.Weather", "Météo", "Weather"); I18n.Register("Lumo.Tab.Look", "Visuel", "Look"); I18n.Register("Lumo.Tab.Effects", "Effets", "Effects");
            I18n.Register("Lumo.Visual", "Visuel du shader", "Shader look"); I18n.Register("Lumo.VisualOff", "Éteint : le jeu garde son ciel et sa lumière.", "Off: the game keeps its own sky and light.");
            I18n.Register("Lumo.Look", "Mode", "Mode"); I18n.Register("Lumo.G.Air", "Fog et rayons", "Fog and sun rays");
            I18n.Register("Lumo.Low", "Bas", "Low");
            I18n.Register("Lumo.Mid", "Moyen", "Medium");
            I18n.Register("Lumo.High", "Haut", "High"); I18n.Register("Lumo.Ultra", "ULTRA", "ULTRA");
            I18n.Register("Lumo.LowInfo", "Le plus de FPS : ciel, soleil, ombres et eau.", "Most FPS: sky, sun, shadows and water.");
            I18n.Register("Lumo.MidInfo", "Ajoute les reflets, les vitres, les lampes et le relief de près.", "Adds reflections, glass, lamps and nearby depth.");
            I18n.Register("Lumo.HighInfo", "Beau et fluide : les reflets montrent toute la map, avec plus de relief.", "Beautiful and smooth: reflections show the whole map, with more depth."); I18n.Register("Lumo.UltraInfo", "Tout au maximum, même loin. Demande un très bon PC.", "Everything at maximum, even far away. Needs a very good PC.");
            I18n.Register("Lumo.EffectsInfo", "Au milieu, rien ne change. Ce menu reste toujours net.", "In the middle, nothing changes. This menu always stays sharp.");
            I18n.Register("Lumo.Reset", "Remettre comme au début", "Reset everything");
            I18n.Register("Lumo.Failed", "Le shader n'a pas pu se charger.", "The shader could not be loaded.");
            if (Tous.Count == 0)
            {
                R("forceSoleil", "Sun", 0f, 1.5f, 1f); R("forceOmbres", "Shadows", 0f, 1.5f, 1f); R("douceur", "Soft", 0f, 3f, 1f);
                R("fogOmbre", "FogShade", 0f, 3f, 1f); R("fogDehors", "FogOutside", 0f, 3f, 1f); R("rayons", "Rays", 0f, 3f, 1f); R("brume", "Haze", 0f, 3f, 1f);
                R("relief", "Relief", 0f, 2f, 1f); R("rebond", "Bounce", 0f, 3f, 1f); R("lampes", "Lamps", 0f, 3f, 1f); R("coinsSombres", "Corners", 0f, 1.5f, 1f);
                R("miroirs", "Mirrors", 0f, 2f, 1f); R("vitres", "Glass", 0f, 2f, 1f); R("solMiroir", "MirrorFloor", 0f, 1f, 0f);
                R("particules", "Particles", 0f, 1.5f, 1f);
                R("hauteurNuages", "CloudHeight", 0f, 500f, 138f); R("quantiteNuages", "CloudAmount", 0f, 2f, 1f); R("tailleNuages", "CloudSize", 0.2f, 2f, 0.5f); R("vitesseNuages", "CloudSpeed", 0f, 10f, 1f); R("ombreNuages", "CloudShadow", 0f, 1.5f, 0.7f); R("fondu", "Fade", 0.1f, 10f, 2.5f);
                R("vagues", "Waves", 0f, 3f, 1f); R("clarteEau", "Clear", 0.3f, 4f, 1f); R("reflets", "Reflections", 0f, 1.5f, 1f); R("sousEau", "Underwater", 0f, 2f, 1f);
                R("luminosite", "Brightness", -1f, 1f, 0f); R("eclat", "Vivid", 0f, 2f, 1f); R("contraste", "Contrast", 0f, 2f, 1f); R("chaleur", "Warmth", -1f, 1f, 0f); R("lueur", "Glow", 0f, 2f, 0f); R("flou", "Blur", 0f, 1f, 0f); R("bordsSombres", "Edges", 0f, 1f, 0f);

                C("Meteo", "Particles", "'x'0.00", "Particules", "Particles", "particules");
                C("Visuel", "AllLights", Fois, "Lampes et lumière", "Lamps and light", "lampes", "rebond"); C("Visuel", "Shadows", Fois, "Ombres", "Shadows", "forceOmbres"); C("Visuel", "AllMirrors", Fois, "Reflets", "Reflections", "miroirs", "vitres", "reflets");
                C("Visuel", "MirrorFloor", "0.0", "Sol miroir", "Mirror floor", "solMiroir"); C("Visuel", "Relief", Fois, "Relief des textures", "Texture depth", "relief"); C("Visuel", "CloudAmount", Fois, "Nuages", "Clouds", "quantiteNuages");
                C("Air", "AllFog", Fois, "Fog", "Fog", "fogOmbre", "fogDehors", "brume"); C("Air", "Rays", Fois, "Rayons du soleil", "Sun rays", "rayons");
                C("Effets", "Brightness", "0.00", "Luminosité", "Brightness", "luminosite"); C("Effets", "Vivid", Fois, "Couleurs", "Colors", "eclat"); C("Effets", "Contrast", Fois, "Contraste", "Contrast", "contraste"); C("Effets", "Warmth", "0.00", "Froid ou chaud", "Cold or warm", "chaleur");
                C("Effets", "Glow", "0.00", "Lueur", "Glow", "lueur"); C("Effets", "Blur", "0.00", "Flou", "Blur", "flou"); C("Effets", "Edges", "0.00", "Bords sombres", "Dark edges", "bordsSombres");
            }
            Lire();
        }

        // Before 1.9.27 the cloud slider gave the same sky from 0.05 to 1: that sky is now in the middle.
        static float NuagesDAvant(float v) => v > 0.03f && v < 1f ? 1f : v;

        void Lire()
        {
            if (MenuPrefs.GetInt(P + "Version", 0) < 3) // clouds: the old default height (380 m) passed above their map
            {
                if (Mathf.Abs(MenuPrefs.GetFloat(P + "CloudHeight", 138f) - 380f) < 1f) { MenuPrefs.SetFloat(P + "CloudHeight", 138f); if (Mathf.Abs(MenuPrefs.GetFloat(P + "CloudSize", 0.5f) - 1f) < 0.01f) MenuPrefs.SetFloat(P + "CloudSize", 0.5f); }
                MenuPrefs.SetInt(P + "Version", 3); MenuPrefs.Save();
            }
            if (MenuPrefs.GetInt(P + "Version", 0) < 4) // image effects really work since 1.9.27: start neutral, unless personal effects were on
            {
                foreach (var r in Effets) MenuPrefs.SetFloat(P + r.Cle, r.Debut); foreach (var x in GorillaFilter.AnciensAllumes()) MenuPrefs.SetFloat(P + x.Key, x.Value);
                MenuPrefs.SetFloat(P + "CloudAmount", NuagesDAvant(MenuPrefs.GetFloat(P + "CloudAmount", 1f))); MenuPrefs.SetInt(P + "Version", 4); MenuPrefs.Save();
            }
            _qualite = Mathf.Clamp(MenuPrefs.GetInt(P + "Quality", 1), 0, 3); _visuel = MenuPrefs.GetInt(P + "Visual", 1) == 1;
            _ciel = MenuPrefs.GetInt(P + "Sky", 1) == 1; _eau = MenuPrefs.GetInt(P + "Water", 1) == 1;
            foreach (var r in Tous) r.V = Mathf.Clamp(MenuPrefs.GetFloat(P + r.Cle, r.Debut), r.Min, r.Max);
            foreach (var c in Curseurs) if (c.R.Length > 1) c.V = Mathf.Clamp(MenuPrefs.GetFloat(P + c.Cle, 1f), 0f, 2f);
            _teinte = new Color(MenuPrefs.GetFloat(P + "SkyR", 1f), MenuPrefs.GetFloat(P + "SkyG", 1f), MenuPrefs.GetFloat(P + "SkyB", 1f));
        }

        static float Nombre(string x) => float.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && !float.IsNaN(f) && !float.IsInfinity(f) ? f : 0f;
        static void Teinte(string[] v) { if (v.Length != 3) return; MenuPrefs.SetFloat(P + "SkyR", Mathf.Clamp01(Nombre(v[0]))); MenuPrefs.SetFloat(P + "SkyG", Mathf.Clamp01(Nombre(v[1]))); MenuPrefs.SetFloat(P + "SkyB", Mathf.Clamp01(Nombre(v[2]))); }
        static void Mettre(string champ, string valeur) { var r = Tous.Find(x => x.Champ == champ); if (r != null) MenuPrefs.SetFloat(P + r.Cle, Mathf.Clamp(Nombre(valeur), r.Min, r.Max)); }

        static void Fois1() { foreach (var c in Curseurs) if (c.R.Length > 1) MenuPrefs.SetFloat(P + c.Cle, 1f); }

        void ToutRemettre()
        {
            foreach (var r in Tous) MenuPrefs.SetFloat(P + r.Cle, r.Debut); Fois1(); Teinte(new[] { "1", "1", "1" }); foreach (string x in Boutons) MenuPrefs.SetInt(P + x, 1);
            MenuPrefs.Save(); Lire(); Appliquer();
        }

        // ---------- un visuel enregistre ----------
        // The whole look in one line "key=value;..." (weather included). The mode is not in it: it depends on the PC.
        static readonly string[] Boutons = { "Sky", "Water" }, Teintes = { "SkyR", "SkyG", "SkyB" };
        static IEnumerable<Reglage> Effets => Curseurs.Where(c => c.Groupe == "Effets").Select(c => c.R[0]);
        static IEnumerable<string> Curseurs01 => Tous.Select(r => r.Cle).Concat(Curseurs.Where(c => c.R.Length > 1).Select(c => c.Cle)).Concat(Teintes);
        internal static string Capturer()
        {
            string N(float x) => x.ToString("R", CultureInfo.InvariantCulture); var t = GorillaWeather.Moi;
            var l = Tous.Select(r => r.Cle + "=" + N(r.V)).Concat(Curseurs.Where(c => c.R.Length > 1).Select(c => c.Cle + "=" + N(c.V))).Concat(Teintes.Concat(Boutons).Select(x => x + "=" + N(Boutons.Contains(x) ? MenuPrefs.GetInt(P + x, 1) : MenuPrefs.GetFloat(P + x, 1f))));
            return string.Join(";", t != null ? l.Append("Hour=" + t.Etape).Append("Weather=" + (int)t.Choisi) : l);
        }
        // "anciens": effects of a look saved before 1.9.27. Its shader colors were never visible in game: not reused.
        internal static void Reprendre(string texte, Dictionary<string, float> anciens)
        {
            if (_moi == null) return; bool neuf = texte.Contains("Contrast="); var connus = new HashSet<string>(neuf ? Curseurs01 : Curseurs01.Except(Effets.Select(r => r.Cle))); if (!neuf) foreach (var x in anciens) MenuPrefs.SetFloat(P + x.Key, x.Value); int heure = int.MinValue, temps = -1;
            foreach (string x in texte.Split(';'))
            {
                int e = x.IndexOf('='); if (e <= 0) continue; string cle = x.Substring(0, e), v = x.Substring(e + 1);
                if (connus.Contains(cle)) MenuPrefs.SetFloat(P + cle, !neuf && cle == "CloudAmount" ? NuagesDAvant(Nombre(v)) : Nombre(v)); else if (Boutons.Contains(cle)) MenuPrefs.SetInt(P + cle, Nombre(v) > 0.5f ? 1 : 0); else if (cle == "Hour") heure = (int)Nombre(v); else if (cle == "Weather") temps = (int)Nombre(v);
            }
            if (GorillaWeather.Moi != null && heure != int.MinValue && temps >= 0) GorillaWeather.Moi.Choisir(heure, temps);
            MenuPrefs.Save(); _moi.Lire(); _moi.Appliquer();
        }

        // ---------- the game's moon ----------
        // The moon picture is not in the mod: it comes from the installed game (Bayou or Metropolis) and is kept in BepInEx/cache/UltimateMenu.
        static string FichierLune => Path.Combine(Dossier, "lune.png");
        Texture2D _lune; DateTime _dateLune;

        void ChargerLune()
        {
            DateTime d = File.Exists(FichierLune) ? File.GetLastWriteTimeUtc(FichierLune) : default; if (d == default || d == _dateLune) return;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "Lumo lune", wrapMode = TextureWrapMode.Clamp }; if (!t.LoadImage(File.ReadAllBytes(FichierLune))) { Destroy(t); return; }
            _dateLune = d; if (_lune != null) Destroy(_lune); _lune = t; if (_moteur != null) _moteur.imageLune = t;
        }

        void PrendreLune()
        {
            if (_lune != null || File.Exists(FichierLune)) return;
            var t = Resources.FindObjectsOfTypeAll<Texture2D>().FirstOrDefault(x => x.name == "GT_Moon"); if (t == null) return;
            var rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB); var avant = RenderTexture.active; Graphics.Blit(t, rt); RenderTexture.active = rt;
            var copie = new Texture2D(t.width, t.height, TextureFormat.RGBA32, false); copie.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0); copie.Apply(); RenderTexture.active = avant; RenderTexture.ReleaseTemporary(rt);
            try { Directory.CreateDirectory(Dossier); File.WriteAllBytes(FichierLune, copie.EncodeToPNG()); ChargerLune(); Log.Info("[Shaders] lune du jeu trouvée"); } catch (IOException e) { Log.Err("MC LUMO lune", e); }
            Destroy(copie);
        }

        // ---------- changements envoyes depuis Unity ----------
        // "Send to my game" button of the Unity project: puts lumo.bundle and reglages.txt here. The game loads them by itself, even while open.
        // Kept in the BepInEx cache, to avoid one more folder next to the mod.
        static string Dossier => Path.Combine(BepInEx.Paths.CachePath, "UltimateMenu");
        static bool _range;

        // Before 1.9.16 these files were in UltimateMenu/Lumo: move them, then remove the folder if empty.
        static void RangerAncien()
        {
            if (_range) return;
            _range = true;
            string ancien = Path.Combine(ReleaseUpdater.DataFolder, "Lumo");
            if (!Directory.Exists(ancien)) return;
            try
            {
                Directory.CreateDirectory(Dossier);
                foreach (string f in Directory.GetFiles(ancien)) { string neuf = Path.Combine(Dossier, Path.GetFileName(f)); if (!File.Exists(neuf)) File.Move(f, neuf); }
                if (Directory.GetFileSystemEntries(ancien).Length == 0) Directory.Delete(ancien);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Log.Err("MC LUMO dossier", e); }
        }
        static string Perso => Path.Combine(Dossier, Fichier);
        float _prochainCoup, _prochainSuivi; DateTime _dateBundle;

        void Surveiller()
        {
            if (Time.unscaledTime < _prochainCoup) return;
            _prochainCoup = Time.unscaledTime + 2f;
            try
            {
                ChargerLune(); string reglages = Path.Combine(Dossier, "reglages.txt");
                if (File.Exists(reglages))
                {
                    string date = File.GetLastWriteTimeUtc(reglages).Ticks.ToString();
                    if (MenuPrefs.GetString(P + "UnityDate", "") != date) { MenuPrefs.SetString(P + "UnityDate", date); Importer(File.ReadAllLines(reglages)); Lire(); Appliquer(); }
                }
                DateTime d = File.Exists(Perso) ? File.GetLastWriteTimeUtc(Perso) : default;
                if (d != _dateBundle && (_bundle != null || _rate)) { Eteindre(); if (_bundle != null) _bundle.Unload(true); _bundle = null; _rate = false; Log.Info("[Shaders] nouveau shader reçu de Unity"); }
            }
            catch (IOException) { } // the file is still being written: try again next time
        }

        static void Importer(string[] lignes)
        {
            Fois1(); bool sansEffets = false; // the game shows exactly what Unity showed
            foreach (string ligne in lignes)
            {
                int egal = ligne.IndexOf('='); if (egal < 0) continue; string nom = ligne.Substring(0, egal), v = ligne.Substring(egal + 1);
                if (nom == "teinteCiel") Teinte(v.Split(' '));
                else if (nom == "ciel" || nom == "eau") MenuPrefs.SetInt(P + (nom == "ciel" ? "Sky" : "Water"), Nombre(v) > 0.5f ? 1 : 0);
                else if (nom == "couleurs") sansEffets = Nombre(v) <= 0.5f;
                else Mettre(nom, v);
            }
            if (sansEffets) foreach (var r in Effets) MenuPrefs.SetFloat(P + r.Cle, r.Debut);
            MenuPrefs.Save(); Log.Info("[Shaders] réglages reçus de Unity");
        }

        void OnEnable() { SceneManager.sceneLoaded += Chargee; SceneManager.sceneUnloaded += Retiree; }
        void OnDisable() { SceneManager.sceneLoaded -= Chargee; SceneManager.sceneUnloaded -= Retiree; Eteindre(); }
        void Chargee(Scene s, LoadSceneMode m) { if (_moteur != null) _moteur.Rafraichir(); PrendreLune(); }
        void Retiree(Scene s) { if (_moteur != null) _moteur.Rafraichir(); }

        void Update()
        {
            if (!_inscrit && MenuUI.Instance != null) { MenuUI.Instance.RegisterPage(Title, Page, MenuCategory.Environnement); MenuUI.Instance.PlaceOnTop(Title, 1); _inscrit = true; }
            Surveiller();
            bool actif = _visuel && _inscrit && !_rate && MenuUI.Instance != null && MenuUI.Instance.IsModEnabled(Title);
            if (!actif) { if (_moteur != null) { Eteindre(); Log.Info("[Shaders] éteint : " + (!_visuel ? "visuel du shader coupé" : _rate ? "erreur" : "page coupée")); } if (GorillaFilter.Instance != null && Time.unscaledTime >= _prochainSuivi) { _prochainSuivi = Time.unscaledTime + 0.25f; GorillaFilter.Instance.Suivre(Effets.Select(r => r.V).ToArray()); } return; }
            if (_moteur == null) Allumer();
            Tablette(); if (_moteur == null) return; var temps = GorillaWeather.Moi; float dt = Time.deltaTime * 0.35f;
            _moteur.pluie = Mathf.MoveTowards(_moteur.pluie, temps != null ? temps.Pluie : 0f, dt); _moteur.neige = Mathf.MoveTowards(_moteur.neige, temps != null ? temps.Neige : 0f, dt);
            _moteur.allege = Souffle.Regler(_qualite);
        }

        void Allumer()
        {
            try
            {
                if (_bundle == null)
                {
                    _dateBundle = File.Exists(Perso) ? File.GetLastWriteTimeUtc(Perso) : default;
                    if (File.Exists(Perso)) { try { _bundle = AssetBundle.LoadFromMemory(File.ReadAllBytes(Perso)); } catch (IOException) { } }
                }
                if (_bundle != null && !_bundle.LoadAllAssets<Shader>().Any(x => x.name == "Hidden/Lumo/Effets")) { _bundle.Unload(true); _bundle = null; Log.Info("[Shaders] shader envoyé par une ancienne version de Unity : on garde celui du mod"); }
                if (_bundle == null)
                {
                    var asm = typeof(GorillaLumo).Assembly;
                    string nom = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(Fichier, StringComparison.OrdinalIgnoreCase));
                    if (nom == null) throw new FileNotFoundException(Fichier);
                    using (var s = asm.GetManifestResourceStream(nom))
                    using (var m = new MemoryStream()) { s.CopyTo(m); _bundle = AssetBundle.LoadFromMemory(m.ToArray()); }
                    if (_bundle == null) throw new InvalidDataException(Fichier);
                }
                var shaders = _bundle.LoadAllAssets<Shader>();
                Shader Trouver(string nom) => shaders.FirstOrDefault(s => s.name == "Hidden/Lumo/" + nom) ?? throw new InvalidDataException(nom);
                LumoMoteur.EstVivant = r => r.GetComponentInParent<VRRig>() != null; LumoMoteur.SansRelief = ObjetDuMod; LumoMoteur.Surface = Sol; LumoMoteur.SurfaceEau = Eau;
                _objet = new GameObject("MC LUMO"); _objet.SetActive(false); DontDestroyOnLoad(_objet);
                var moteur = _objet.AddComponent<LumoMoteur>();
                moteur.ombre = Trouver("Ombre"); moteur.lumiere = Trouver("Lumiere"); moteur.cielShader = Trouver("Ciel"); moteur.airShader = Trouver("Air"); moteur.eauShader = Trouver("Eau");
                moteur.nuagesShader = Trouver("Nuages"); moteur.refletsShader = Trouver("Reflets"); moteur.sousEauShader = Trouver("SousEau"); moteur.infosShader = Trouver("Infos"); moteur.vitreShader = Trouver("Vitre"); moteur.meteoShader = Trouver("Meteo"); moteur.effetsShader = Trouver("Effets");
                moteur.sondes = _bundle.LoadAllAssets<ComputeShader>().FirstOrDefault();
                moteur.nuages = _bundle.LoadAllAssets<Texture2D>().FirstOrDefault();
                moteur.imageLune = _lune; moteur.SuivreHeure(HeureDuJeu, HeureConnue); moteur.SuivreMap(Zone); LumoMoteur.Filme = Filme;
                _moteur = moteur; Appliquer(); _objet.SetActive(true); Allume = true;
                Log.Info("[Shaders] allumé");
            }
            catch (Exception e) { _rate = true; Log.Err("Shaders", e); Eteindre(); }
        }

        void Eteindre()
        {
            Allume = false; _moteur = null; RendreEcrans();
            if (_objet != null) Destroy(_objet);
            _objet = null;
        }

        internal static float Fondu => _moi != null && _moi._moteur != null ? _moi._moteur.fondu : 2.5f;
        void Appliquer()
        {
            var m = _moteur; if (m == null) return;
            m.qualite = _qualite; m.ciel = _ciel; m.eau = _eau; m.couleurs = true; m.teinteCiel = _teinte;
            foreach (var r in Tous) r.F.SetValue(m, r.V);
            foreach (var c in Curseurs) if (c.R.Length > 1) foreach (var r in c.R) r.F.SetValue(m, Mathf.Clamp(r.V * c.V, r.Min, r.Max));
        }

        // The game knows what we walk on (footsteps, sliding): helps to recognize ice, metal, wood...
        static string Sol(Renderer r)
        {
            if (!r.TryGetComponent(out GorillaSurfaceOverride s)) return null; var joueur = GorillaLocomotion.GTPlayer.Instance; var liste = joueur != null && joueur.materialDatasSO != null ? joueur.materialDatasSO.datas : null;
            return liste != null && s.overrideIndex >= 0 && s.overrideIndex < liste.Count ? liste[s.overrideIndex].matName : null;
        }
        // Water height when the head is in it
        static float Eau(Vector3 oeil)
        {
            var j = GorillaLocomotion.GTPlayer.Instance; if (j == null || !j.HeadInWater || j.headCollider == null || (j.headCollider.transform.position - oeil).sqrMagnitude > 1f || !VraieEau(j)) return float.NaN; float y = j.WaterSurfaceForHead.surfacePoint.y;
            return y > oeil.y - 0.5f ? y : oeil.y + 20f;
        }

        // The game also uses its water volumes for swimming in the air (space) and for lava: no underwater effect there.
        static bool VraieEau(GorillaLocomotion.GTPlayer j)
        {
            var l = j.HeadOverlappingWaterVolumes; if (l == null) return false; for (int i = 0; i < l.Count; i++) if (l[i] != null && l[i].isActiveAndEnabled && l[i].LiquidType == GorillaLocomotion.GTPlayer.LiquidType.Water) return true; return false;
        }

        // Which zone the player is in: each one has its sky and clouds. Between two open zones, the outdoor one wins.
        static readonly Dictionary<GTZone, string> _nomsZones = new Dictionary<GTZone, string>();
        static string Zone()
        {
            var z = ZoneManagement.instance; if (z == null || z.activeZones == null) return null; string mieux = null; int rang = -1;
            foreach (var q in z.activeZones) { if (!_nomsZones.TryGetValue(q, out string nom)) _nomsZones[q] = nom = q.ToString(); int k = LumoMoteur.Rang(nom); if (k > rang) { rang = k; mieux = nom; } }
            return mieux;
        }

        // The game's clock: step of the day + progress to the next one.
        static float _heure = 3f;
        static float HeureDuJeu()
        {
            var jeu = BetterDayNightManager.instance;
            if (jeu != null) _heure = Mathf.Clamp(jeu.currentTimeIndex, 0, 9) + Mathf.Clamp(jeu.currentLerp, 0f, 0.999f);
            return _heure;
        }

        // At startup the game does not know the hour yet: the sun waits (30 s at most, when offline).
        static bool HeureConnue() => Time.realtimeSinceStartup > 90f || GorillaNetworking.GorillaComputer.instance != null && GorillaNetworking.GorillaComputer.instance.startupMillis != 0L;

        // ---------- filming tablet ----------
        static readonly Dictionary<int, bool> _filme = new Dictionary<int, bool>(); static readonly List<Camera> _films = new List<Camera>();
        static bool Filme(Camera c)
        {
            int id = c.GetInstanceID(); if (_filme.TryGetValue(id, out bool oui)) return oui;
            oui = c.GetComponent("LckCamera") != null; _filme[id] = oui; if (oui) { _films.RemoveAll(x => x == null); _films.Add(c); } return oui;
        }
        // Its small screen shows the image before colors: they are already added when you look at it.
        readonly Dictionary<UnityEngine.UI.RawImage, Texture> _ecrans = new Dictionary<UnityEngine.UI.RawImage, Texture>(); float _prochainEcran, _chercheEcrans;
        bool DejaBrute(Texture finie, Texture brute) { foreach (var e in _ecrans) if (e.Key != null && e.Value == finie && e.Key.texture == brute && e.Key.isActiveAndEnabled) return true; return false; }
        void Tablette()
        {
            if (Time.unscaledTime < _prochainEcran) return; _prochainEcran = Time.unscaledTime + 0.5f;
            bool tout = Time.unscaledTime >= _chercheEcrans; if (tout) _chercheEcrans = Time.unscaledTime + 3f; // looking for every screen of the game is expensive
            foreach (var film in _films)
            {
                if (film == null || !film.isActiveAndEnabled || film.targetTexture == null) continue; Texture finie = film.targetTexture, brute = _moteur != null ? _moteur.ImageBrute(film) : null; if (brute == null || !tout && DejaBrute(finie, brute)) continue;
                foreach (var ecran in FindObjectsByType<UnityEngine.UI.RawImage>(FindObjectsSortMode.None)) if (ecran.texture == finie) { _ecrans[ecran] = finie; ecran.texture = brute; } else if (_ecrans.TryGetValue(ecran, out var a) && a == finie && ecran.texture == null) ecran.texture = brute;
            }
            if (_ecrans.Count > 0 && (_moteur == null || !_films.Exists(f => f != null && f.isActiveAndEnabled))) RendreEcrans();
        }
        void RendreEcrans() { foreach (var e in _ecrans) if (e.Key != null) e.Key.texture = e.Value; _ecrans.Clear(); }

        // The mod's 3D objects keep their texture as is (no relief). They live outside the map scenes, like this object.
        static bool ObjetDuMod(Renderer r) => _moi != null && _moi._objet != null && r.gameObject.scene == _moi._objet.scene || r.transform.root.name.StartsWith("UltimateMenu") || r.transform.root.name.StartsWith("GorillaMocap");

        // ---------- menu ----------
        static readonly string[] Lourds = { "AllLights", "AllMirrors", "MirrorFloor", "Relief" }; // no effect in Optimization mode: not shown
        void Regler(MenuUI ui, string groupe)
        {
            foreach (var c in Curseurs)
            {
                if (c.Groupe != groupe || _qualite == 0 && Lourds.Contains(c.Cle)) continue; bool seul = c.R.Length == 1; Reglage r = c.R[0]; float avant = seul ? r.V : c.V;
                float v = ui.Slider(I18n.T("Lumo." + c.Cle), avant, seul ? r.Min : 0f, seul ? r.Max : 2f, c.Format); if (Mathf.Approximately(v, avant)) continue;
                if (seul) r.V = v; else c.V = v; MenuPrefs.SetFloat(P + c.Cle, v); MenuPrefs.Save(); Appliquer();
            }
        }

        void Bouton(MenuUI ui, string texte, ref bool valeur, string cle)
        {
            bool v = ui.Toggle(I18n.T(texte), valeur);
            if (v == valeur) return;
            valeur = v; MenuPrefs.SetInt(P + cle, v ? 1 : 0); MenuPrefs.Save(); Appliquer();
        }

        void Page(MenuUI ui)
        {
            _onglet = ui.ModePicker(new[] { I18n.T("Lumo.Tab.Weather"), I18n.T("Lumo.Tab.Look"), I18n.T("Lumo.Tab.Effects") }, _onglet, 3);
            if (GorillaFilter.Instance != null) GorillaFilter.Instance.Visuels(ui); // saved looks: on the 3 tabs
            if (_onglet == 0) { var t = GorillaWeather.Moi; if (t != null) t.Dessiner(ui); if (_visuel && !_rate && t != null && t.Pluie + t.Neige > 0f) { ui.BeginCard(); Regler(ui, "Meteo"); ui.EndCard(); } return; }
            if (_onglet == 2) { PageEffets(ui); return; }
            ui.Section(I18n.T("Lumo.Look"));
            ui.BeginCard();
            if (_rate) ui.Label(I18n.T("Lumo.Failed"), Theme.Red);
            else
            {
                Bouton(ui, "Lumo.Visual", ref _visuel, "Visual");
                if (_visuel)
                {
                    int q = ui.ModePicker(new[] { I18n.T("Lumo.Low"), I18n.T("Lumo.Mid"), I18n.T("Lumo.High"), I18n.T("Lumo.Ultra") }, _qualite);
                    if (q != _qualite) { _qualite = q; MenuPrefs.SetInt(P + "Quality", q); MenuPrefs.Save(); Appliquer(); }
                }
                ui.Label(I18n.T(!_visuel ? "Lumo.VisualOff" : _qualite == 0 ? "Lumo.LowInfo" : _qualite == 1 ? "Lumo.MidInfo" : _qualite == 2 ? "Lumo.HighInfo" : "Lumo.UltraInfo"), Theme.Text, 9);
            }
            ui.EndCard();
            bool marche = _visuel && !_rate; ui.Section(I18n.T("Lumo.Settings"));
            ui.BeginCard();
            if (marche) Regler(ui, "Visuel");
            if (GorillaMiror.Instance != null) GorillaMiror.Instance.Dessiner(ui);
            ui.EndCard();
            if (!marche) return;
            ui.ExpandableSection(I18n.T("Lumo.G.Air"), "", ref _fogOuvert, () => Regler(ui, "Air")); // closed at first: the fog is only touched on purpose
            if (ui.Btn(I18n.T("Lumo.Reset"), ui.TB3, Theme.Text)) ui.Later(ToutRemettre);
        }

        // A few quick settings. In the middle, the image is the shader's and nothing more is drawn.
        void PageEffets(MenuUI ui)
        {
            ui.Section(I18n.T("Lumo.Tab.Effects"));
            ui.BeginCard();
            Regler(ui, "Effets");
            ui.Label(I18n.T("Lumo.EffectsInfo"), Theme.Text, 9);
            ui.EndCard();
            if (ui.Btn(I18n.T("Lumo.Reset"), ui.TB3, Theme.Text)) ui.Later(() => { foreach (var r in Effets) MenuPrefs.SetFloat(P + r.Cle, r.Debut); MenuPrefs.Save(); Lire(); Appliquer(); });
        }
    }
}
#nullable restore
#endregion

#region GorillaWeather
#nullable disable
namespace UltimateMenu
{
    using System.Collections.Generic;
    using System.Linq;
    using UnityEngine;
    using UnityEngine.SceneManagement;

    // Time of day and weather, for the local player only. Shown in the Weather tab of GorillaLumo.
    public class GorillaWeather : MonoBehaviour
    {
        const string P = "MUM_Weather_";
        internal enum Ciel { Auto, Beau, Pluie, Neige }
        internal static GorillaWeather Moi { get; private set; }

        // The game's 10 steps of the day: 0 night, 1 and 2 dawn, 3 = 10 am, 4 noon, 5 = 3 pm, 6 and 7 evening, 8 and 9 night.
        static readonly string[] NomEtape = { "night", "sunrise", "sunrise", "10am", "noon", "3pm", "sunset", "sunset", "night", "night" };
        static readonly int[] Choix = { -1, 0, 1, 3, 4, 5, 6 };

        int _etape = -1; Ciel _ciel; float _volume = 0.5f, _prochain;
        bool _heurePosee, _cielPose;

        /// <summary>Strength of the rain and snow to show (0 or 1). MC LUMO fades to it.</summary>
        internal float Pluie { get; private set; }
        internal float Neige { get; private set; }

        void Awake()
        {
            Moi = this;
            I18n.Register("Weather.Auto", "Auto", "Auto"); I18n.Register("Weather.Clear", "Beau temps", "Clear"); I18n.Register("Weather.Rain", "Pluie", "Rain"); I18n.Register("Weather.Snow", "Neige", "Snow");
            I18n.Register("Weather.Hour", "Heure", "Time of day"); I18n.Register("Weather.Sky", "Temps", "Weather");
            I18n.Register("Weather.Now", "En ce moment : {0}, {1}", "Right now: {0}, {1}");
            I18n.Register("Weather.Is.Clear", "beau temps", "clear sky"); I18n.Register("Weather.Is.Rain", "pluie", "rain"); I18n.Register("Weather.Is.Snow", "neige", "snow");
            I18n.Register("Weather.Local", "Toi seul vois ce changement.", "Only you can see this change.");
            I18n.Register("Weather.NeedLook", "Allume le visuel pour choisir pluie ou neige : sans lui, le jeu met celle de la saison.", "Turn on the look to pick rain or snow: without it, the game uses the one of the season.");
            Lire();
        }
        void OnEnable() { SceneManager.sceneLoaded += Chargee; }
        void OnDisable() { SceneManager.sceneLoaded -= Chargee; Rendre(); }
        void OnDestroy() { if (Moi == this) Moi = null; }
        void Chargee(Scene s, LoadSceneMode m) { _chercher = Time.unscaledTime + 1f; _chercheBruit = 0f; }

        void Lire()
        {
            _etape = MenuPrefs.GetInt(P + "Hour", -1); if (!Choix.Contains(_etape)) _etape = -1;
            _ciel = (Ciel)Mathf.Clamp(MenuPrefs.GetInt(P + "Sky", 0), 0, 3); _volume = Mathf.Clamp01(MenuPrefs.GetFloat(P + "Volume", 0.5f));
        }

        // For saved looks
        internal int Etape => _etape; internal Ciel Choisi => _ciel;
        internal void Choisir(int etape, int ciel)
        {
            MenuPrefs.SetInt(P + "Hour", etape); MenuPrefs.SetInt(P + "Sky", ciel); Lire(); _chercher = 0f; Poser();
        }

        static BetterDayNightManager Jeu => BetterDayNightManager.instance;
        static bool Hiver => Jeu != null && Jeu.currentSeason == BetterDayNightManager.Season.Winter;
        static bool JeuPleut => Jeu != null && Jeu.weatherCycle != null && Jeu.weatherCycle.Length > 0 && Jeu.CurrentWeather() == BetterDayNightManager.WeatherType.Raining;
        static bool Existe(int etape) { var r = Jeu != null ? Jeu.timeOfDayRange : null; return etape < 0 || r == null || etape < r.Length && r[etape] > 0; }

        // The actual weather: your choice, otherwise the game's (its rain is snow in winter)
        Ciel Vrai => _ciel != Ciel.Auto ? _ciel : !JeuPleut ? Ciel.Beau : Hiver ? Ciel.Neige : Ciel.Pluie;

        void Update()
        {
            bool actif = MenuUI.Instance != null && MenuUI.Instance.IsModEnabled(GorillaLumo.Title);
            if (!actif) { Rendre(); return; }
            Ciel v = Vrai; Pluie = v == Ciel.Pluie ? 1f : 0f; Neige = v == Ciel.Neige ? 1f : 0f;
            if (Time.unscaledTime >= _prochain) { _prochain = Time.unscaledTime + 0.5f; Poser(); }
            if (Jeu != null) LumoFondu.Avancer(Jeu, GorillaLumo.Fondu);
            Cacher(); Sonner();
        }

        // Joining a room erases the game's choices: check twice per second that they are still there.
        void Poser()
        {
            var j = Jeu; if (j == null) return;
            if (_etape >= 0 && Existe(_etape)) { if (j.currentSetting != TimeSettings.Static || j.currentTimeIndex != _etape) j.SetTimeOfDay(_etape, true); _heurePosee = true; }
            else if (_heurePosee) { j.ClearTimeOfDay(true); _heurePosee = false; }
            if (_ciel != Ciel.Auto)
            {
                // With MC LUMO, it draws the rain or snow (everywhere, at any hour). Without it, ask the game.
                var voulu = GorillaLumo.Allume || _ciel == Ciel.Beau ? BetterDayNightManager.WeatherType.None : BetterDayNightManager.WeatherType.Raining;
                if (!j.overrideWeather || j.overrideWeatherType != voulu) j.SetFixedWeather(voulu, true); _cielPose = true;
            }
            else if (_cielPose) { j.ClearFixedWeather(true); _cielPose = false; }
        }

        void Rendre()
        {
            Pluie = Neige = 0f; var j = Jeu; LumoFondu.Arreter(j);
            if (j != null && _heurePosee) j.ClearTimeOfDay(true); if (j != null && _cielPose) j.ClearFixedWeather(true); _heurePosee = _cielPose = false;
            foreach (var r in _caches) if (r != null) r.forceRenderingOff = false; _caches.Clear(); RendreMachines(); _machines.Clear(); _chercher = 0f; if (_son != null && _son.isPlaying) _son.Stop();
        }

        // ---------- the original rain and snow ----------
        // MC LUMO draws its own: hide the game's, or both would show.
        readonly List<ParticleSystemRenderer> _caches = new List<ParticleSystemRenderer>(); float _chercher; bool _cache;
        void Cacher()
        {
            bool oui = GorillaLumo.Allume && (_ciel != Ciel.Auto || Pluie + Neige > 0f);
            if (oui && !_cache) _chercher = 0f;
            if (GorillaLumo.Allume && Time.unscaledTime >= _chercher)
            {
                _chercher = oui ? Time.unscaledTime + 30f : float.MaxValue; _caches.RemoveAll(x => x == null); _machines.RemoveAll(x => x.R == null); // nothing to hide: only look when a map arrives
                foreach (var r in FindObjectsByType<ParticleSystemRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None)) if (EstMachine(r)) { if (!_machines.Any(x => x.R == r)) _machines.Add(new Machine { R = r }); } else if (!_caches.Contains(r) && EstMeteo(r)) _caches.Add(r);
                _cache = false;
            }
            if (oui == _cache) return; _cache = oui; foreach (var r in _caches) if (r != null) r.forceRenderingOff = oui;
        }
        static readonly string[] Autres = { "ball", "man", "cone", "globe", "board", "bow", "cannon", "angel", "foot", "step", "brain", "train", "drain", "grain", "impact", "splash", "hit", "trail", "throw" };
        internal static bool EstMeteo(ParticleSystemRenderer r)
        {
            string n = r.name.ToLowerInvariant(); bool systeme = n.Contains("weather system"); if (!systeme && !n.Contains("snow") && !n.Contains("rain")) return false; // the name first: it is fast
            if (Autres.Any(n.Contains) || r.GetComponentInParent<VRRig>(true) != null) return false; if (systeme || n.StartsWith("snow partic")) return true; var t = r.transform.parent;
            string pere = t != null ? t.name.ToLowerInvariant() : ""; if (pere == "newoutside") return true; // the mall rain
            for (int i = 0; i < 4 && t != null; i++, t = t.parent) { string p = t.name.ToLowerInvariant(); if (p.Contains("weather") || p == "snow" || p == "rain") return true; } return false;
        }

        // ---------- the mall snow machine ----------
        // It keeps blowing: only the picture of its flakes is replaced.
        sealed class Machine { public ParticleSystemRenderer R; public Material Avant; public ParticleSystemRenderMode Mode; public bool Planche, Pose; }
        readonly List<Machine> _machines = new List<Machine>();
        static bool EstMachine(ParticleSystemRenderer r) => r.name.StartsWith("Snow") && r.transform.parent != null && r.transform.parent.name.StartsWith("SnowBlower");
        void LateUpdate()
        {
            if (_machines.Count == 0) return; var neuf = GorillaLumo.Allume && Lumo.LumoMoteur.Actif != null ? Lumo.LumoMoteur.Actif.FloconsMachine : null; if (neuf == null) { RendreMachines(); return; }
            foreach (var m in _machines)
            {
                if (m.R == null || m.R.sharedMaterial == neuf) continue; var ici = m.R.sharedMaterial; if (ici != null && ici.shader != neuf.shader) m.Avant = ici; m.R.sharedMaterial = neuf; if (m.Pose) continue; m.Pose = true;
                m.Mode = m.R.renderMode; m.R.renderMode = ParticleSystemRenderMode.Billboard; if (m.R.TryGetComponent(out ParticleSystem p)) { var t = p.textureSheetAnimation; m.Planche = t.enabled; t.enabled = false; } // the flake fills the whole small square
            }
        }
        void RendreMachines()
        {
            foreach (var m in _machines) if (m.Pose) { m.Pose = false; if (m.R == null || m.Avant == null) continue; m.R.sharedMaterial = m.Avant; m.R.renderMode = m.Mode; if (m.R.TryGetComponent(out ParticleSystem p)) { var t = p.textureSheetAnimation; t.enabled = m.Planche; } }
        }

        // ---------- the sound of rain ----------
        AudioSource _son; AudioClip _bruit; float _chercheBruit;
        void Sonner()
        {
            bool oui = _ciel == Ciel.Pluie && GorillaLumo.Allume && _volume > 0f; if (!oui) { if (_son != null && _son.isPlaying) _son.Stop(); return; }
            if (_bruit == null)
            {
                if (Time.unscaledTime < _chercheBruit) return; _chercheBruit = Time.unscaledTime + 20f;
                _bruit = FindObjectsByType<TimeOfDayDependentAudio>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(a => a.myWeather == BetterDayNightManager.WeatherType.Raining && a.audioSources != null && a.name.ToLowerInvariant().Contains("rain"))
                    .SelectMany(a => a.audioSources).Where(s => s != null && s.clip != null).Select(s => s.clip).FirstOrDefault();
                if (_bruit == null) return;
            }
            if (_son == null) { _son = gameObject.AddComponent<AudioSource>(); _son.loop = true; _son.spatialBlend = 0f; _son.playOnAwake = false; }
            _son.volume = _volume * 0.5f * (Lumo.LumoMoteur.Actif != null ? Lumo.LumoMoteur.Actif.MeteoIci : 1f); // no rain sound in caves, space or above the clouds
            if (!_son.isPlaying) { _son.clip = _bruit; _son.Play(); }
        }

        // ---------- menu ----------
        static string Nom(Ciel c) => I18n.T(c == Ciel.Pluie ? "Weather.Is.Rain" : c == Ciel.Neige ? "Weather.Is.Snow" : "Weather.Is.Clear");
        internal void Dessiner(MenuUI ui)
        {
            var j = Jeu; if (j == null) { ui.Label(I18n.T("TimeWeather.NotFound"), Theme.Red); return; }
            ui.BeginCard();
            ui.Label(string.Format(I18n.T("Weather.Now"), I18n.T("TimeWeather.Time." + NomEtape[Mathf.Clamp(j.currentTimeIndex, 0, 9)]), Nom(Vrai)), Theme.Accent, 12, true);
            ui.EndCard();

            ui.Section(I18n.T("Weather.Hour"));
            ui.BeginCard();
            var heures = Choix.Where(Existe).ToArray(); int avant = Mathf.Max(0, System.Array.IndexOf(heures, _etape));
            int apres = ui.ModePicker(heures.Select(h => h < 0 ? I18n.T("Weather.Auto") : I18n.T("TimeWeather.Time." + NomEtape[h])).ToArray(), avant, 4);
            if (apres != avant) { _etape = heures[apres]; MenuPrefs.SetInt(P + "Hour", _etape); MenuPrefs.Save(); Poser(); }
            ui.EndCard();

            ui.Section(I18n.T("Weather.Sky"));
            ui.BeginCard();
            int c = ui.ModePicker(new[] { I18n.T("Weather.Auto"), I18n.T("Weather.Clear"), I18n.T("Weather.Rain"), I18n.T("Weather.Snow") }, (int)_ciel, 4);
            if (c != (int)_ciel) { _ciel = (Ciel)c; MenuPrefs.SetInt(P + "Sky", c); MenuPrefs.Save(); _chercher = 0f; Poser(); }
            if (_ciel == Ciel.Pluie && GorillaLumo.Allume)
            {
                float v = ui.Slider(I18n.T("TimeWeather.RainVolume"), _volume, 0f, 1f, "0.00");
                if (!Mathf.Approximately(v, _volume)) { _volume = v; MenuPrefs.SetFloat(P + "Volume", v); MenuPrefs.Save(); }
            }
            ui.Label(I18n.T(GorillaLumo.Allume ? "Weather.Local" : "Weather.NeedLook"), Theme.Text, 9);
            ui.EndCard();
        }
    }
}
#nullable restore
#endregion

#region LumoFondu
namespace UltimateMenu
{
    using System;
    using System.Collections.Generic;
    using HarmonyLib;
    using UnityEngine;

    // Blends smoothly between two lights painted in the map when the hour changes.
    static class LumoFondu
    {
        static readonly AccessTools.FieldRef<PerSceneRenderData, Dictionary<string, Texture2D>> Cache = AccessTools.FieldRefAccess<PerSceneRenderData, Dictionary<string, Texture2D>>("lightmapsCache");
        static readonly Func<PerSceneRenderData, string, Texture2D> Charger = AccessTools.MethodDelegate<Func<PerSceneRenderData, string, Texture2D>>(AccessTools.Method(typeof(PerSceneRenderData), "GetLightmap"));
        static readonly Action<BetterDayNightManager, float> Curseur = AccessTools.MethodDelegate<Action<BetterDayNightManager, float>>(AccessTools.Method(typeof(BetterDayNightManager), "ChangeLerps"));
        static readonly AccessTools.FieldRef<BetterDayNightManager, Coroutine> Eclair = AccessTools.FieldRefAccess<BetterDayNightManager, Coroutine>("animatingLightFlash");
        static readonly AccessTools.FieldRef<BetterDayNightManager, int> TempsA = AccessTools.FieldRefAccess<BetterDayNightManager, int>("fromWeatherIndex"), TempsB = AccessTools.FieldRefAccess<BetterDayNightManager, int>("toWeatherIndex");

        static string _a, _b, _veutA, _veutB; static float _l, _veutL, _elan, _attente; static bool _actif, _passe, _refaire, _eclair; // shown / asked by the game

        static string Nom(BetterDayNightManager j, int etape, int temps) => (j.weatherCycle[temps] == BetterDayNightManager.WeatherType.Raining ? j.dayNightWeatherLightmapNames : j.dayNightLightmapNames)[etape];
        static void Demande(BetterDayNightManager j, int a, int b) { _veutA = Nom(j, a, TempsA(j)); _veutB = Nom(j, b, TempsB(j)); }

        internal static void Avancer(BetterDayNightManager j, float secondes)
        {
            if (j.weatherCycle == null || j.weatherCycle.Length == 0 || j.dayNightLightmapNames == null || j.timeOfDayRange == null) return;
            bool eclair = Eclair(j) != null; if (eclair) { _eclair = true; return; } // a lightning bolt: the game handles it
            if (!_actif || _eclair)
            {
                Demande(j, j.currentTimeIndex, (j.currentTimeIndex + 1) % j.timeOfDayRange.Length); _a = _veutA; _b = _veutB; _l = _veutL = j.currentLerp; _elan = 0f; _actif = _refaire = true; _eclair = false;
            }
            if (_refaire) { _refaire = false; Poser(_a, _b); }
            float but = _veutL;
            if (_a != _veutA || _b != _veutB)
            {
                bool aOk = _a == _veutA || _a == _veutB, bOk = _b == _veutA || _b == _veutB, fin = bOk ? !(aOk && _l < 0.5f) : !aOk && _l >= 0.5f; but = fin ? 1f : 0f; // the most useful end
                string ici = fin ? _b : _a, a = _veutA, b = _veutB; float depart = ici == _veutA ? 0f : 1f; if (ici != _veutA && ici != _veutB) { a = ici; b = _veutL < 0.5f ? _veutA : _veutB; depart = 0f; }
                bool pret = Pret(a, b);
                if (_l == but)
                {
                    _attente += Time.deltaTime; if (pret || _attente > 5f) { Poser(a, b); _a = a; _b = b; _l = but = depart; _elan = 0f; _attente = 0f; if (_a == _veutA && _b == _veutB) but = _veutL; }
                }
            }
            else _attente = 0f;
            _l = Mathf.SmoothDamp(_l, but, ref _elan, Mathf.Max(0.03f, secondes * 0.4f), Mathf.Infinity, Time.deltaTime); if (Mathf.Abs(_l - but) < 0.003f) { _l = but; _elan = 0f; }
            _passe = true; try { Curseur(j, Mathf.Clamp01(_l)); } finally { _passe = false; }
        }

        internal static void Arreter(BetterDayNightManager j)
        {
            if (!_actif) return; _actif = _eclair = false; if (j == null) return; Curseur(j, j.currentLerp); j.RequestRepopulateLightmaps();
        }

        static bool Pret(string a, string b) // loads what is missing, without changing the image
        {
            bool ok = true;
            foreach (var r in BetterDayNightManager.allScenesRenderData)
            {
                if (r == null || r.singleLightmap != null || r.representativeRenderer == null) continue; var c = Cache(r);
                if (!c.ContainsKey(a)) { Charger(r, a); ok = false; } if (!c.ContainsKey(b)) { Charger(r, b); ok = false; }
            }
            return ok;
        }

        static void Poser(string a, string b) // maps that already show a and b are left alone, or the game would drop what was just loaded
        {
            var l = LightmapSettings.lightmaps;
            foreach (var r in BetterDayNightManager.allScenesRenderData) if (r != null && (r.representativeRenderer == null || r.CheckShouldRepopulate() || !r.IsLightmapsWithNamesLoaded(a, b))) r.PopulateLightmaps(a, b, l);
            LightmapSettings.lightmaps = l;
        }

        [HarmonyPatch(typeof(BetterDayNightManager), "ChangeLerps")]
        static class PrendreCurseur
        {
            static bool Prefix(BetterDayNightManager __instance, float newLerp) { if (!_actif || _passe || Eclair(__instance) != null) return true; _veutL = newLerp; return false; }
        }

        [HarmonyPatch(typeof(BetterDayNightManager), "PopulateAllLightmaps", typeof(int), typeof(int))]
        static class PrendreLumieres
        {
            static bool Prefix(BetterDayNightManager __instance, object[] __args) { if (!_actif || Eclair(__instance) != null) return true; Demande(__instance, (int)__args[0], (int)__args[1]); _refaire = true; return false; }
        }
    }
}
#endregion

#region GorillaMiror
namespace UltimateMenu
{
    using UnityEngine;
    using UnityEngine.SceneManagement;

    // Manages the in-game mirror and its rendering quality.
    public class GorillaMiror : MonoBehaviour
    {
        public static GorillaMiror Instance { get; private set; }
        Camera mc, mcG;
        int bw, bh, bwG, bhG, q;
        bool rdy, wasEn = true;

        const int MinQ = 1, MaxQ = 8;

        bool Enabled => MenuUI.Instance != null && MenuUI.Instance.IsModEnabled(GorillaLumo.Title);

        void Awake()
        {
            Instance = this;
            // It had its own page: someone who turned it off keeps the game's own quality.
            const string old = "MUM_ModEnabled_Miror.Title";
            if (MenuPrefs.HasKey(old) && MenuPrefs.GetInt(old, 1) == 0) { MenuPrefs.SetInt("MUM_MirorQuality", MinQ); MenuPrefs.DeleteKey(old); MenuPrefs.Save(); }
            q = Mathf.Clamp(MenuPrefs.GetInt("MUM_MirorQuality", 2), MinQ, MaxQ);
        }
        void Start() => SceneManager.sceneLoaded += OnSceneLoaded;
        void OnDestroy() => SceneManager.sceneLoaded -= OnSceneLoaded;

        void Update()
        {
            bool now = Enabled;
            if (now == wasEn) return;
            wasEn = now;

            if (now) { if (!rdy) Setup(); Apply(q); }
            else Apply(MinQ);
        }

        void OnSceneLoaded(Scene s, LoadSceneMode m) { if (s.name == "City") Setup(); }

        void Setup()
        {
            if (!Enabled) return;
            var root = GameObject.Find("City_Pretty");
            if (root == null) return;

            var mG = FindChild(root.transform, "DressingRoom_Mirrors_Prefab");
            var m = root.transform.Find("CosmeticsRoomAnchor/nicegorillastore_prefab/DressingRoom_Mirrors_Prefab");
            if (m == null || mG == null) return;

            m.GetChild(1).gameObject.SetActive(false);
            mc = m.GetComponentInChildren<Camera>();
            mcG = mG.GetComponentInChildren<Camera>();
            if (mc == null || mcG == null) return;
            if (mc.targetTexture == null || mcG.targetTexture == null) return;

            mc.farClipPlane = 40f;
            mc.targetTexture.filterMode = mcG.targetTexture.filterMode = FilterMode.Point;

            if (bw == 0)
            {
                bw = mc.targetTexture.width; bh = mc.targetTexture.height;
                bwG = mcG.targetTexture.width; bhG = mcG.targetTexture.height;
            }

            SetLayers(root.transform);
            rdy = true;
            Apply(Enabled ? q : MinQ);
        }

        void Apply(int qty)
        {
            if (!rdy || mc == null || mcG == null) { rdy = false; return; }
            int v = Mathf.Clamp(qty, MinQ, MaxQ);
            Resize(mc.targetTexture, bw * v, bh * v);
            Resize(mcG.targetTexture, bwG * v, bhG * v);
        }

        static void Resize(RenderTexture rt, int w, int h)
        {
            if (rt.width == w && rt.height == h) return;
            bool active = RenderTexture.active == rt;
            rt.Release(); rt.width = w; rt.height = h; rt.Create();
            if (active) RenderTexture.active = rt;
        }

        static void SetLayers(Transform t)
        {
            if (t.gameObject.layer == LayerMask.NameToLayer("NoMirror")) t.gameObject.layer = 0;
            foreach (Transform c in t) SetLayers(c);
        }

        static Transform FindChild(Transform p, string name)
        {
            foreach (Transform c in p)
            {
                if (c.name == name) return c;
                var f = FindChild(c, name);
                if (f != null) return f;
            }
            return null;
        }

        /// <summary>One slider in the shader page.</summary>
        internal void Dessiner(MenuUI ui)
        {
            int nq = ui.IntSlider(I18n.T("Lumo.CityMirror"), q, MinQ, MaxQ, 100f);
            if (nq != q)
            {
                q = nq;
                MenuPrefs.SetInt("MUM_MirorQuality", q);
                MenuPrefs.Save();
                if (Enabled) Apply(q);
            }
            if (q > 3) ui.Label(I18n.T("Miror.PerfWarning"), Theme.Yellow, 9, true);
        }
    }
}
#endregion

#region Souffle
namespace UltimateMenu
{
    using UnityEngine;
    using UnityEngine.XR;

    // Keeps the headset at its own speed: soft and far effects get lighter when a frame takes too long.
    static class Souffle
    {
        const float Window = 2f;
        static int _step;
        static float _time, _total, _nextRaise, _refresh, _refreshAt; static int _frames, _wait, _calm;
        static readonly System.Collections.Generic.List<XRDisplaySubsystem> Displays = new System.Collections.Generic.List<XRDisplaySubsystem>();

        // 0 = everything, 2 = the lightest. The low mode has nothing left to remove, ULTRA keeps everything on purpose, and Optimisation already follows the speed by itself.
        internal static int Regler(int quality)
        {
            if (quality == 0 || quality > 2 || !XRSettings.isDeviceActive || GorillaOptimizer.Works) { _step = 0; _time = _total = 0f; _frames = _calm = 0; return 0; }
            float delta = Time.unscaledDeltaTime, now = Time.unscaledTime;
            if (delta > .5f) { _time = _total = 0f; _frames = 0; return _step; } // loading
            float drawn = HeadsetClock.Read(); if (drawn > 0f) { _total += drawn; _frames++; }
            _time += delta; if (_time < Window) return _step;
            float gpu = _frames > 0 ? _total / _frames : 0f; _time = _total = 0f; _frames = 0;
            if (gpu <= 0f) return _step;
            if (_wait > 0) { _wait--; return _step; } // this window holds the change itself
            float budget = 1000f / Refresh(now);
            // SteamVR needs a part of every picture for itself: above about 80 % of the time, pictures are already late.
            if (gpu > budget * .79f) { _calm = 0; if (_step < 2) { _step++; _wait = 1; _nextRaise = now + 45f; } }
            else if (_step > 0 && now >= _nextRaise && gpu < budget * .66f) { if (++_calm >= 5) { _step--; _calm = 0; _wait = 1; _nextRaise = now + 45f; } }
            else _calm = 0;
            return _step;
        }

        static float Refresh(float now)
        {
            if (now < _refreshAt) return _refresh;
            _refreshAt = now + 10f; _refresh = 72f;
            SubsystemManager.GetSubsystems(Displays);
            foreach (var display in Displays) if (display.running && display.TryGetDisplayRefreshRate(out float rate) && rate > 30f) _refresh = rate;
            return _refresh;
        }
    }
}
#endregion

#region GorillaFilter
namespace UltimateMenu
{
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using URP = UnityEngine.Rendering.Universal;
    using UnityEngine;

    // Screen filter = real URP post-processing.
    // Enabling the mod loads gorillafilter.bundle (global Volume + PostProcessData) and forces post-processing on every game camera.
    public class GorillaFilter : MonoBehaviour
    {
        public static GorillaFilter Instance { get; private set; }
        // The settings are those of the Effects tab. The shader draws them itself when it is on; this is only used when its look is off.
        public bool Enabled => Perso && MenuUI.Instance != null && MenuUI.Instance.IsModEnabled(GorillaLumo.Title) && !GorillaLumo.Allume;
        internal static bool Perso { get; private set; }
        static void Allumer(bool oui) { if (Perso == oui) return; Perso = oui; MenuPrefs.SetInt(P + "On", oui ? 1 : 0); MenuPrefs.Save(); }

        const string P = "MUM_SCF_V2_";
        const string PresetListKey = P + "PresetList";
        const string BundleSuffix = "gorillafilter.bundle";
        const string PrefabName = "GorillaPostFX";
        const float StartupDelay = 5f;

        // ---------- slider table ----------
        const int FExposure = 0, FContrast = 1, FSaturation = 2, FHue = 3, FTemp = 4, FTint = 5, FShadows = 6, FMidtones = 7, FHighlights = 8,
                  FBloomI = 9, FBloomT = 10, FBloomS = 11, FVigI = 12, FVigS = 13, FChroma = 14, FGrain = 15, FLens = 16, FPanini = 17, FMotion = 18, FBlur = 19;
        struct Def
        {
            public string key, fmt; public float min, max, def; public int group;
            public Def(string k, float mn, float mx, float d, string f, int g) { key = k; min = mn; max = mx; def = d; fmt = f; group = g; }
        }
        static readonly Def[] Defs =
        {
            new Def("Filter.Brightness", -3f, 3f, 0f, "0.00", 0),
            new Def("Filter.Contrast", -100f, 100f, 0f, "0", 0),
            new Def("Filter.Saturation", -100f, 100f, 0f, "0", 0),
            new Def("Filter.FxHue", -180f, 180f, 0f, "0", 0),
            new Def("Filter.Warmth", -100f, 100f, 0f, "0", 0),
            new Def("Filter.FxTint", -100f, 100f, 0f, "0", 0),
            new Def("Filter.FxShadows", -1f, 1f, 0f, "0.00", 0),
            new Def("Filter.FxMidtones", -1f, 1f, 0f, "0.00", 0),
            new Def("Filter.FxHighlights", -1f, 1f, 0f, "0.00", 0),
            new Def("Filter.FxBloomI", 0f, 3f, 0f, "0.00", 1),
            new Def("Filter.FxBloomT", 0f, 2f, 0.9f, "0.00", 1),
            new Def("Filter.FxBloomS", 0f, 1f, 0.7f, "0.00", 1),
            new Def("Filter.Vignette", 0f, 1f, 0f, "0.00", 2),
            new Def("Filter.VignetteSoftness", 0.01f, 1f, 0.4f, "0.00", 2),
            new Def("Filter.FxChroma", 0f, 1f, 0f, "0.00", 2),
            new Def("Filter.Grain", 0f, 1f, 0f, "0.00", 2),
            new Def("Filter.FxLens", -1f, 1f, 0f, "0.00", 2),
            new Def("Filter.FxPanini", 0f, 1f, 0f, "0.00", 2),
            new Def("Filter.FxMotion", 0f, 1f, 0f, "0.00", 2),
            new Def("Filter.FxBlur", 0f, 1f, 0f, "0.00", 2),
        };
        static float[] DefaultValues() { var a = new float[Defs.Length]; for (int i = 0; i < a.Length; i++) a[i] = Defs[i].def; return a; }

        // ---------- state ----------
        float[] _v = DefaultValues();
        Color _colorFilter = Color.white;
        bool _active, _failed, _hooked, _applyDue;
        const int LooksPerPage = 4;
        int _lookPage, _shownLookPages = 1;
        string _currentLook;
        float _activateAfter, _saveDue;
        AssetBundle _bundle;
        GameObject _volumeGo;
        UnityEngine.Rendering.Volume _vol;
        string _newPresetName = "";
        readonly List<string> _presets = new List<string>();
        sealed class CamState { public Camera cam; public bool post; public LayerMask mask; public object mode; }
        readonly Dictionary<int, CamState> _cams = new Dictionary<int, CamState>();

        void Awake()
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
            LoadState();
            LoadPresetList();
            _activateAfter = Time.unscaledTime + StartupDelay;
        }
        void Update()
        {
            bool on = Enabled;
            if (on && !_active && !_failed && Time.unscaledTime >= _activateAfter) Activate();
            else if (!on) { if (_active) Deactivate(); _failed = false; }
            if (_applyDue) { _applyDue = false; ApplyEffects(); _saveDue = Time.unscaledTime + 0.6f; }
            if (_saveDue > 0f && Time.unscaledTime >= _saveDue) { _saveDue = 0f; SaveState(); }
        }
        void OnDestroy()
        {
            if (_active) Deactivate();
            if (_bundle != null) _bundle.Unload(true);
            if (Instance == this) Instance = null;
        }

        // ---------- activation ----------
        void Activate()
        {
            if (!LoadBundle()) { _failed = true; return; }
            EnsureRendererPostProcessing();
            var prefab = _bundle.LoadAsset<GameObject>(PrefabName);
            if (prefab == null) { Log.Info("[PostFX] Prefab " + PrefabName + " not found in bundle."); _failed = true; return; }
            _volumeGo = Instantiate(prefab);
            DontDestroyOnLoad(_volumeGo);
            _vol = _volumeGo.GetComponent<UnityEngine.Rendering.Volume>();
            if (_vol == null)
            {
                Log.Info("[PostFX] Volume script missing on prefab (URP version mismatch?).");
                Destroy(_volumeGo); _volumeGo = null; _failed = true; return;
            }
            if (!_hooked) { UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += OnBeginCamera; _hooked = true; }
            _active = true;
            ApplyEffects();
            Log.Info("[PostFX] Active.");
        }
        void Deactivate()
        {
            _active = false;
            if (_hooked) { UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= OnBeginCamera; _hooked = false; }
            RestoreCameras();
            if (_volumeGo != null) Destroy(_volumeGo);
            _volumeGo = null; _vol = null;
            Log.Info("[PostFX] Disabled.");
        }
        bool LoadBundle()
        {
            if (_bundle != null) return true;
            try
            {
                var asm = typeof(GorillaFilter).Assembly;
                string res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(BundleSuffix, System.StringComparison.OrdinalIgnoreCase));
                if (res == null) throw new System.IO.FileNotFoundException("Embedded resource not found: " + BundleSuffix);
                byte[] data;
                using (var s = asm.GetManifestResourceStream(res))
                using (var ms = new System.IO.MemoryStream()) { s.CopyTo(ms); data = ms.ToArray(); }
                _bundle = AssetBundle.LoadFromMemory(data);
                if (_bundle == null) throw new System.Exception("AssetBundle.LoadFromMemory returned null");
                Log.Info("[PostFX] Bundle loaded: " + string.Join(", ", _bundle.GetAllAssetNames()));
                return true;
            }
            catch (System.Exception e) { Log.Err("PostFX bundle", e); return false; }
        }
        // The game's URP renderer ships without post-processing data: give it the one from the bundle, then rebuild the renderers.
        void EnsureRendererPostProcessing()
        {
            try
            {
                var asset = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
                if (asset == null) { Log.Info("[PostFX] No render pipeline asset."); return; }
                const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var listField = asset.GetType().GetFields(all).FirstOrDefault(f => f.FieldType.IsArray && f.FieldType.GetElementType().Name == "ScriptableRendererData");
                if (listField == null) { Log.Info("[PostFX] Renderer data list not found."); return; }
                var datas = listField.GetValue(asset) as System.Array;
                if (datas == null) return;
                var ppd = _bundle != null ? _bundle.LoadAllAssets().FirstOrDefault(a => a != null && a.GetType().Name == "PostProcessData") : null;
                bool changed = false;
                foreach (var rd in datas)
                {
                    if (rd == null) continue;
                    var f = rd.GetType().GetFields(all).FirstOrDefault(x => x.FieldType.Name == "PostProcessData");
                    if (f == null || f.GetValue(rd) != null) continue;
                    if (ppd != null && f.FieldType.IsAssignableFrom(ppd.GetType())) { f.SetValue(rd, ppd); changed = true; Log.Info("[PostFX] postProcessData assigned from bundle."); }
                }
                if (changed)
                {
                    var destroy = asset.GetType().GetMethod("DestroyRenderers", all);
                    if (destroy != null) destroy.Invoke(asset, null);
                }
            }
            catch (System.Exception e) { Log.Err("PostFX renderer", e); }
        }

        // ---------- cameras ----------
        // Volume update mode lives in a non-public field in this URP version: reached by reflection (found by type name).
        static FieldInfo _volModeField;
        static bool _volModeSearched;
        static FieldInfo VolModeField()
        {
            if (!_volModeSearched)
            {
                _volModeSearched = true;
                _volModeField = typeof(URP.UniversalAdditionalCameraData)
                    .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(f => f.FieldType.Name == "VolumeFrameworkUpdateMode");
                if (_volModeField == null) Log.Info("[PostFX] volume update mode field NOT FOUND");
            }
            return _volModeField;
        }
        static object GetVolMode(URP.UniversalAdditionalCameraData d)
        {
            try { var f = VolModeField(); return f != null ? f.GetValue(d) : null; } catch { return null; }
        }
        static void SetVolMode(URP.UniversalAdditionalCameraData d, object mode)
        {
            try { var f = VolModeField(); if (f != null && mode != null) f.SetValue(d, mode); } catch { }
        }
        static object _everyFrame; // the same for every camera
        static void ForceEveryFrame(URP.UniversalAdditionalCameraData d)
        {
            try
            {
                var f = VolModeField();
                if (f == null) return;
                var every = _everyFrame ??= System.Enum.Parse(f.FieldType, "EveryFrame");
                if (!every.Equals(f.GetValue(d))) f.SetValue(d, every);
            }
            catch { }
        }
        static string PathOf(Transform t)
        {
            string s = t.name;
            while (t.parent != null) { t = t.parent; s = t.name + "/" + s; }
            return s;
        }
        // Runs right before every camera renders: post-processing and per-frame volume updates are forced ON, whatever the game did.
        void OnBeginCamera(UnityEngine.Rendering.ScriptableRenderContext ctx, Camera cam)
        {
            if (!_active || cam == null || cam.cameraType != CameraType.Game) return;
            var data = URP.CameraExtensions.GetUniversalAdditionalCameraData(cam);
            if (data == null || data.renderType == URP.CameraRenderType.Overlay) return;
            int id = cam.GetInstanceID();
            if (!_cams.ContainsKey(id))
            {
                var mode = GetVolMode(data);
                _cams[id] = new CamState { cam = cam, post = data.renderPostProcessing, mask = data.volumeLayerMask, mode = mode };
                VisualCameraDepth.Acquire(id, data);
                Log.Info("[PostFX] camera '" + PathOf(cam.transform) + "' rt=" + (cam.targetTexture != null) + " post(before)=" + data.renderPostProcessing + " volMode(before)=" + (mode != null ? mode.ToString() : "?"));
            }
            data.renderPostProcessing = true;
            data.requiresDepthTexture = true;
            data.volumeLayerMask = ~0;
            ForceEveryFrame(data);
        }
        void RestoreCameras()
        {
            foreach (var entry in _cams)
            {
                VisualCameraDepth.Release(entry.Key);
                var s = entry.Value;
                if (s.cam == null) continue;
                var d = s.cam.GetComponent<URP.UniversalAdditionalCameraData>();
                if (d == null) continue;
                d.renderPostProcessing = s.post; d.volumeLayerMask = s.mask;
                SetVolMode(d, s.mode);
            }
            _cams.Clear();
        }

        // ---------- effects (real URP volume overrides) ----------
        T Comp<T>(UnityEngine.Rendering.VolumeProfile p) where T : UnityEngine.Rendering.VolumeComponent
        {
            T c;
            if (p.TryGet(out c) && c != null) return c;
            return p.Add<T>(true);
        }
        void ApplyEffects()
        {
            if (_vol == null) return;
            _vol.weight = 1f;
            var p = _vol.profile;
            if (p == null) return;
            try
            {
                var ca = Comp<URP.ColorAdjustments>(p);
                ca.active = true;
                ca.postExposure.Override(_v[FExposure]); ca.contrast.Override(_v[FContrast]);
                ca.saturation.Override(_v[FSaturation]); ca.hueShift.Override(_v[FHue]); ca.colorFilter.Override(_colorFilter);
                PutExtras(p);
                var tm = Comp<URP.Tonemapping>(p);
                tm.active = false;   // no tonemapping: the bundle profile ships ACES, so it is switched off explicitly
                tm.mode.Override(URP.TonemappingMode.None);

                var bloom = Comp<URP.Bloom>(p);
                bloom.active = _v[FBloomI] > 0.001f;
                bloom.intensity.Override(_v[FBloomI]); bloom.threshold.Override(_v[FBloomT]); bloom.scatter.Override(_v[FBloomS]);
            }
            catch (System.Exception e) { Log.Err("PostFX effects", e); }
        }
        void PutExtras(UnityEngine.Rendering.VolumeProfile p)
        {
            float V(int i) => _v[i]; bool On(int i) => Mathf.Abs(V(i)) > 0.001f;
            var wb = Comp<URP.WhiteBalance>(p);
            wb.active = On(FTemp) || On(FTint); wb.temperature.Override(V(FTemp)); wb.tint.Override(V(FTint));
            var lgg = Comp<URP.LiftGammaGain>(p);
            lgg.active = On(FShadows) || On(FMidtones) || On(FHighlights);
            lgg.lift.Override(new Vector4(1f, 1f, 1f, V(FShadows)));
            lgg.gamma.Override(new Vector4(1f, 1f, 1f, V(FMidtones)));
            lgg.gain.Override(new Vector4(1f, 1f, 1f, V(FHighlights)));
            var vig = Comp<URP.Vignette>(p);
            vig.active = On(FVigI); vig.intensity.Override(V(FVigI)); vig.smoothness.Override(_v[FVigS]);
            var chr = Comp<URP.ChromaticAberration>(p);
            chr.active = On(FChroma); chr.intensity.Override(V(FChroma));
            var gr = Comp<URP.FilmGrain>(p);
            gr.active = On(FGrain); gr.type.Override(URP.FilmGrainLookup.Medium1); gr.intensity.Override(V(FGrain));
            var ld = Comp<URP.LensDistortion>(p);
            ld.active = On(FLens); ld.intensity.Override(V(FLens));
            var pa = Comp<URP.PaniniProjection>(p);
            pa.active = On(FPanini); pa.distance.Override(V(FPanini));
            var mb = Comp<URP.MotionBlur>(p);
            mb.active = On(FMotion); mb.mode.Override(URP.MotionBlurMode.CameraOnly); mb.intensity.Override(V(FMotion));
            var dof = Comp<URP.DepthOfField>(p);
            dof.active = On(FBlur);
            dof.mode.Override(URP.DepthOfFieldMode.Gaussian);
            dof.gaussianStart.Override(0f); dof.gaussianEnd.Override(0.01f);
            dof.gaussianMaxRadius.Override(Mathf.Lerp(0.5f, 1.5f, V(FBlur)));
            dof.highQualitySampling.Override(true);
        }
        // The old effects, with the names of the Effects tab.
        static Dictionary<string, float> Convertir(float[] v) => new Dictionary<string, float>
        {
            ["Brightness"] = Mathf.Clamp(v[FExposure] * .5f, -1f, 1f), ["Vivid"] = Mathf.Clamp(1f + v[FSaturation] * .01f, 0f, 2f), ["Contrast"] = Mathf.Clamp(1f + v[FContrast] * .01f, 0f, 2f),
            ["Warmth"] = Mathf.Clamp(v[FTemp] * .01f, -1f, 1f), ["Glow"] = Mathf.Clamp(v[FBloomI] * .5f, 0f, 2f), ["Blur"] = Mathf.Clamp01(v[FBlur]), ["Edges"] = Mathf.Clamp01(v[FVigI])
        };
        /// <summary>The effects set before 1.9.27, if they were on.</summary>
        internal static Dictionary<string, float> AnciensAllumes()
        {
            var v = DefaultValues(); if (MenuPrefs.GetInt(P + "On", 0) == 1 && MenuPrefs.HasKey(P + "Init")) for (int i = 0; i < v.Length; i++) v[i] = Mathf.Clamp(MenuPrefs.GetFloat(P + "V" + i, Defs[i].def), Defs[i].min, Defs[i].max);
            return Convertir(v);
        }
        /// <summary>The shader look is off: use the Effects tab settings (brightness, colors, contrast, warmth, glow, blur, edges).</summary>
        internal void Suivre(IReadOnlyList<float> e)
        {
            var v = DefaultValues(); v[FExposure] = e[0] * 2f; v[FSaturation] = (e[1] - 1f) * 100f; v[FContrast] = (e[2] - 1f) * 100f; v[FTemp] = e[3] * 100f; v[FBloomI] = e[4] * 2f; v[FBlur] = e[5]; v[FVigI] = e[6];
            if (v.SequenceEqual(_v)) return; _v = v; _colorFilter = Color.white; _applyDue = true; Allumer(!IsNeutral);
        }

        // ---------- saved state ----------
        void SaveState()
        {
            for (int i = 0; i < _v.Length; i++) MenuPrefs.SetFloat(P + "V" + i, _v[i]);
            MenuPrefs.SetFloat(P + "Weight", 1f);
            MenuPrefs.SetFloat(P + "CfR", _colorFilter.r); MenuPrefs.SetFloat(P + "CfG", _colorFilter.g); MenuPrefs.SetFloat(P + "CfB", _colorFilter.b);
            MenuPrefs.SetInt(P + "Init", 1);
            MenuPrefs.Save();
        }
        void LoadState()
        {
            Perso = MenuPrefs.GetInt(P + "On", 0) == 1;
            if (!MenuPrefs.HasKey(P + "Init")) return;
            for (int i = 0; i < _v.Length; i++) _v[i] = Mathf.Clamp(MenuPrefs.GetFloat(P + "V" + i, Defs[i].def), Defs[i].min, Defs[i].max);
            _colorFilter = new Color(MenuPrefs.GetFloat(P + "CfR", 1f), MenuPrefs.GetFloat(P + "CfG", 1f), MenuPrefs.GetFloat(P + "CfB", 1f));
            if (!Perso) Neutral(); else ApplyStrength(MenuPrefs.GetFloat(P + "Weight", 1f));
        }
        void Neutral() { _v = DefaultValues(); _colorFilter = Color.white; }
        // The old "strength" slider multiplied every effect: the same picture is kept by putting it into the values.
        void ApplyStrength(float strength)
        {
            strength = Mathf.Clamp01(strength); if (strength > .999f) return;
            for (int i = 0; i < _v.Length; i++) if (i != FBloomT && i != FBloomS && i != FVigS) _v[i] *= strength;
            _colorFilter = Color.Lerp(Color.white, _colorFilter, strength); _applyDue = true;
        }

        // ---------- saved looks: weather, shader and image together ----------
        static string PresetKey(string name) { return P + "Pr_" + name + "_"; }
        void LoadPresetList()
        {
            _presets.Clear();
            string raw = MenuPrefs.GetString(PresetListKey, "");
            if (string.IsNullOrEmpty(raw)) return;
            _presets.AddRange(raw.Split('\n').Where(n => !string.IsNullOrWhiteSpace(n)));
            // Import every preset, including ones not loaded in this session.
            foreach (string name in _presets)
            {
                string k = PresetKey(name);
                for (int i = 0; i < Defs.Length; i++) MenuPrefs.GetFloat(k + "V" + i, Defs[i].def);
                MenuPrefs.GetFloat(k + "CfR", 1f); MenuPrefs.GetFloat(k + "CfG", 1f); MenuPrefs.GetFloat(k + "CfB", 1f);
                if (MenuPrefs.HasKey(k + "Visual")) MenuPrefs.GetString(k + "Visual", "");
                if (MenuPrefs.HasKey(k + "Weight")) MenuPrefs.GetFloat(k + "Weight", 1f);
                if (MenuPrefs.HasKey(k + "Lumo")) MenuPrefs.GetString(k + "Lumo", "");
            }
        }
        void SavePresetList() { MenuPrefs.SetString(PresetListKey, string.Join("\n", _presets)); MenuPrefs.Save(); }
        void SavePreset(string name)
        {
            name = new string((name ?? "").Where(c => !char.IsControl(c)).Take(64).ToArray()).Trim();
            for (int n = 1; name.Length == 0; n++) { string free = I18n.T("Lumo.LookName") + " " + n; if (!_presets.Contains(free)) name = free; }
            if (_presets.Count >= 64 && !_presets.Contains(name)) return;
            string k = PresetKey(name);
            for (int i = 0; i < _v.Length; i++) MenuPrefs.SetFloat(k + "V" + i, _v[i]);
            MenuPrefs.SetFloat(k + "CfR", _colorFilter.r); MenuPrefs.SetFloat(k + "CfG", _colorFilter.g); MenuPrefs.SetFloat(k + "CfB", _colorFilter.b);
            MenuPrefs.SetFloat(k + "Weight", 1f);
            MenuPrefs.SetString(k + "Lumo", GorillaLumo.Capturer());
            if (!_presets.Contains(name)) _presets.Add(name);
            _currentLook = name; _lookPage = _presets.IndexOf(name) / LooksPerPage;
            SavePresetList();
        }
        void LoadPreset(string name)
        {
            string k = PresetKey(name);
            if (!MenuPrefs.HasKey(k + "V0")) return;
            for (int i = 0; i < _v.Length; i++) _v[i] = Mathf.Clamp(MenuPrefs.GetFloat(k + "V" + i, Defs[i].def), Defs[i].min, Defs[i].max);
            _colorFilter = new Color(MenuPrefs.GetFloat(k + "CfR", 1f), MenuPrefs.GetFloat(k + "CfG", 1f), MenuPrefs.GetFloat(k + "CfB", 1f));
            ApplyStrength(MenuPrefs.GetFloat(k + "Weight", 1f));
            GorillaLumo.Reprendre(MenuPrefs.GetString(k + "Lumo", ""), Convertir(_v));
            _currentLook = name; SaveState(); Allumer(!IsNeutral);
            _applyDue = true;
        }
        bool IsNeutral
        {
            get
            {
                for (int i = 0; i < _v.Length; i++) if (i != FBloomT && i != FBloomS && i != FVigS && Mathf.Abs(_v[i]) > .0005f) return false;
                return _colorFilter == Color.white;
            }
        }
        void DeletePreset(string name)
        {
            string k = PresetKey(name);
            for (int i = 0; i < Defs.Length; i++) MenuPrefs.DeleteKey(k + "V" + i);
            foreach (var s in new[] { "CfR", "CfG", "CfB", "Weight", "Visual", "Lumo" }) MenuPrefs.DeleteKey(k + s);
            _presets.Remove(name); if (_currentLook == name) _currentLook = null;
            SavePresetList();
        }

        // ---------- menu page ----------
        /// <summary>The saved looks, shown at the top of the three tabs.</summary>
        internal void Visuels(MenuUI ui)
        {
            ui.Section(I18n.T("Lumo.Looks"));
            ui.BeginCard();
            GUILayout.BeginHorizontal();
            _newPresetName = ui.TextField(_newPresetName, 0, I18n.T("Lumo.LookHint"));
            GUILayout.Space(8f * UI.Scale);
            bool save = ui.SmallBtn(I18n.T("Filter.SaveAs"), null, null, fit: true);
            GUILayout.EndHorizontal();
            int pages = Mathf.Max(1, (_presets.Count + LooksPerPage - 1) / LooksPerPage);
            _lookPage = Mathf.Clamp(_lookPage, 0, pages - 1);
            string load = null, delete = null;
            for (int i = _lookPage * LooksPerPage; i < Mathf.Min(_presets.Count, (_lookPage + 1) * LooksPerPage); i++)
            {
                if (ui.ChoiceRow(_presets[i], _presets[i] == _currentLook, true, out bool remove)) load = _presets[i];
                if (remove) delete = _presets[i];
            }
            if (Event.current.type == EventType.Layout) _shownLookPages = pages;
            if (_shownLookPages > 1) _lookPage = ui.PlaylistPager(Mathf.Min(_lookPage, pages - 1), pages);
            ui.Label(I18n.T("Lumo.LooksInfo"), Theme.Text, 9);
            ui.EndCard();
            // One row more or less: done before the next drawing.
            if (save) { string name = _newPresetName; ui.Later(() => SavePreset(name)); _newPresetName = ""; GUI.FocusControl(null); }
            else if (delete != null) ui.Later(() => DeletePreset(delete));
            else if (load != null) ui.Later(() => LoadPreset(load));
        }

    }
}
#endregion

#region VisualCameraDepth
namespace UltimateMenu
{
    // Both visual effects may request camera depth; restore the original override after the last one stops.
    internal static class VisualCameraDepth
    {
        sealed class Request
        {
            internal UnityEngine.Rendering.Universal.UniversalAdditionalCameraData CameraData;
            internal UnityEngine.Rendering.Universal.CameraOverrideOption Original;
            internal int Count;
        }
        static readonly System.Collections.Generic.Dictionary<int, Request> Requests = new System.Collections.Generic.Dictionary<int, Request>();
        internal static void Acquire(int id, UnityEngine.Rendering.Universal.UniversalAdditionalCameraData data)
        {
            if (!Requests.TryGetValue(id, out var request) || request.CameraData != data)
                Requests[id] = request = new Request { CameraData = data, Original = data.requiresDepthOption };
            request.Count++;
        }
        internal static void Release(int id)
        {
            if (!Requests.TryGetValue(id, out var request) || --request.Count > 0) return;
            Requests.Remove(id);
            if (request.CameraData != null) request.CameraData.requiresDepthOption = request.Original;
        }
    }
}
#endregion
