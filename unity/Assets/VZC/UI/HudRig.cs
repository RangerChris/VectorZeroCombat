// §8.6 HUD chrome — the uGUI port of render/Hud.tsx: difficulty picker →
// match start (§10.2), a mockup-plate top bar (credits / timer / unit count),
// build bar, selection panel with formation switches, unit roster, tactical
// minimap, alert feed and the victory banner. Dumb chrome over the pure view
// models (Sim.Hud) — every rule lives in the sim; this only sets .text/.color.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using VZC.Presentation;
using VZC.Sim;

namespace VZC.UI
{
    public sealed class HudRig : MonoBehaviour
    {
        /// <summary>§10.2: the seed stays fixed; only the difficulty is player input.</summary>
        public static readonly uint[] MatchSeed = new uint[] { 1337, 24, 60, 5 };

        public SimDriver Driver;
        public readonly HashSet<int> Selected = new HashSet<int>();

        private static readonly string[] Formations = { "wedge", "line", "echelon", "ball" };
        private static readonly string[] BuildKinds =
        {
            Kinds.Drone, Kinds.Helicopter, Kinds.FighterJet, Kinds.EwJammer,
            Kinds.Interceptor, Kinds.Awacs, Kinds.StealthBomber,
            Kinds.RadarStation, Kinds.SupplyDepot, Kinds.AaBattery,
        };

        private GameObject picker, topBar, buildBar, selectionPanel, rosterPanel, minimapPanel;
        private Text creditsText, incomeText, timerText, countText, queueText, banner;
        private readonly List<(string Kind, Button Btn, Text CostText)> buildButtons = new();
        private readonly Dictionary<int, GameObject> rosterCards = new();
        private readonly Dictionary<int, GameObject> selectionCards = new();
        private Text[] alertTexts;
        private GameObject alertPanel;
        private readonly List<Alert> alertFeed = new();
        private RawImage minimapImage;
        private Texture2D minimapTexture;
        private readonly Color32[] minimapBlit = new Color32[MinimapModel.W * MinimapModel.H];
        private Font font;
        private double nextRefresh;

        /// <summary>vz.game's GameBootstrap wires the sim; VZC.UI attaches the HUD
        /// itself after scene load (Presentation cannot reference UI — asmdef cycle).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            var driver = FindAnyObjectByType<SimDriver>();
            if (driver == null) return;
            var go = new GameObject("vz.hud");
            var rig = go.AddComponent<HudRig>();
            rig.Driver = driver;
        }

        private void Awake()
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.matchWidthOrHeight = 0.5f;
            gameObject.AddComponent<GraphicRaycaster>();
            if (FindAnyObjectByType<EventSystem>() == null)
            {
                var es = new GameObject("vz.eventsystem");
                es.AddComponent<EventSystem>();
                es.AddComponent<InputSystemUIInputModule>();
            }

            BuildPicker();
            BuildTopBar();
            BuildBuildBar();
            BuildSelectionPanel();
            BuildRosterPanel();
            BuildMinimap();
            BuildAlerts();
            BuildBanner();
            SetMatchChrome(false);
        }

        private void Start()
        {
            minimapTexture = new Texture2D(MinimapModel.W, MinimapModel.H, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            minimapImage.texture = minimapTexture;
        }

        // --- construction ------------------------------------------------------

        private Text Label(Transform parent, string name, int size, Rgb rgb,
            TextAnchor align = TextAnchor.UpperLeft, FontStyle style = FontStyle.Normal)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = align;
            t.color = ColorOf(rgb);
            t.rectTransform.sizeDelta = Vector2.zero; // callers set anchors; no 100×100 default inflation
            return t;
        }

        private static Color ColorOf(Rgb rgb)
        {
            return new Color((float)rgb.R, (float)rgb.G, (float)rgb.B, 1f);
        }

        /// <summary>§8.6 panel chrome: dark tinted plate with the cool border hairline.</summary>
        private GameObject Panel(Transform parent, string name, Color bg,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = bg;
            var rect = (RectTransform)go.transform;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            go.AddComponent<Outline>().effectColor = new Color(0x1d / 255f, 0x3a / 255f, 0x56 / 255f, 1f);
            return go;
        }

        /// <summary>Full-stretch text inside a button-sized rect.</summary>
        private Text StretchLabel(Transform parent, string name, int size, Rgb rgb, FontStyle style = FontStyle.Normal)
        {
            var t = Label(parent, name, size, rgb, TextAnchor.MiddleCenter, style);
            t.rectTransform.anchorMin = Vector2.zero;
            t.rectTransform.anchorMax = Vector2.one;
            return t;
        }

        private Button Button_(Transform parent, string name,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = Panel(parent, name, new Color(0x10 / 255f, 0x1c / 255f, 0x2c / 255f, 1f),
                anchorMin, anchorMax, offsetMin, offsetMax);
            var btn = go.AddComponent<Button>();
            var colors = btn.colors;
            colors.disabledColor = new Color(0x10 / 255f, 0x1c / 255f, 0x2c / 255f, 0.35f);
            btn.colors = colors;
            return btn;
        }

        private void BuildPicker()
        {
            picker = Panel(transform, "vz.picker", ColorOf(Theme.Bg),
                Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var title = Label(picker.transform, "title", 44, Theme.Bright, TextAnchor.MiddleCenter, FontStyle.Bold);
            title.rectTransform.anchorMin = new Vector2(0, 0.62f);
            title.rectTransform.anchorMax = new Vector2(1, 0.72f);
            title.text = "VECTOR ZERO COMBAT";
            var sub = Label(picker.transform, "sub", 11, Theme.Dim, TextAnchor.MiddleCenter);
            sub.rectTransform.anchorMin = new Vector2(0, 0.55f);
            sub.rectTransform.anchorMax = new Vector2(1, 0.61f);
            sub.text = "tactical air command · proof of concept";
            var hint = Label(picker.transform, "hint", 11, Theme.Dim, TextAnchor.MiddleCenter);
            hint.rectTransform.anchorMin = new Vector2(0, 0.44f);
            hint.rectTransform.anchorMax = new Vector2(1, 0.5f);
            hint.text = "choose the enemy AI's difficulty — no resource cheats at any level";
            var choices = new[] { "easy", "medium", "hard" };
            for (var i = 0; i < choices.Length; i++)
            {
                var btn = Button_(picker.transform, "btn." + choices[i],
                    new Vector2(0.5f - 0.26f + i * 0.19f, 0.28f), new Vector2(0.5f - 0.08f + i * 0.19f, 0.38f),
                    Vector2.zero, Vector2.zero);
                var label = StretchLabel(btn.transform, "label", 17, Theme.Text);
                label.text = choices[i].ToUpperInvariant();
                var difficulty = choices[i];
                btn.onClick.AddListener(() => StartMatch(difficulty));
            }
        }

        private void StartMatch(string difficulty)
        {
            if (Driver != null && Driver.State != null) return;
            if (Driver == null) return;
            Driver.NewMatch(MatchSeed, difficulty);
            picker.SetActive(false);
            SetMatchChrome(true);
        }

        private void BuildTopBar()
        {
            // mockup-plate skin: a top strip [credits | timer | units]; the sim has
            // no fog-visible enemy credits, so the right chip shows the roster count
            topBar = Panel(transform, "vz.topbar", new Color(0.05f, 0.08f, 0.13f, 0.92f),
                new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(-175, -52), new Vector2(175, -12));
            creditsText = Label(topBar.transform, "credits", 18, Theme.Bright, TextAnchor.MiddleCenter, FontStyle.Bold);
            creditsText.rectTransform.anchorMin = new Vector2(0.01f, 0.4f);
            creditsText.rectTransform.anchorMax = new Vector2(0.37f, 1);
            incomeText = Label(topBar.transform, "income", 10, HudStyle.Ok, TextAnchor.MiddleCenter);
            incomeText.rectTransform.anchorMin = new Vector2(0.01f, 0.05f);
            incomeText.rectTransform.anchorMax = new Vector2(0.37f, 0.42f);
            timerText = Label(topBar.transform, "timer", 18, Theme.Bright, TextAnchor.MiddleCenter, FontStyle.Bold);
            timerText.rectTransform.anchorMin = new Vector2(0.4f, 0.4f);
            timerText.rectTransform.anchorMax = new Vector2(0.6f, 1);
            countText = Label(topBar.transform, "count", 18, Theme.Text, TextAnchor.MiddleCenter, FontStyle.Bold);
            countText.rectTransform.anchorMin = new Vector2(0.63f, 0.4f);
            countText.rectTransform.anchorMax = new Vector2(0.99f, 1);
        }

        private void BuildBuildBar()
        {
            buildBar = Panel(transform, "vz.buildbar", new Color(0.05f, 0.08f, 0.13f, 0.92f),
                new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(-370, 118), new Vector2(370, 268));
            queueText = Label(buildBar.transform, "queue", 11, Theme.Dim, TextAnchor.MiddleLeft);
            queueText.rectTransform.anchorMin = new Vector2(0.01f, 0.15f);
            queueText.rectTransform.anchorMax = new Vector2(0.14f, 0.9f);
            queueText.text = "queue: 0";
            for (var i = 0; i < BuildKinds.Length; i++)
            {
                var kind = BuildKinds[i];
                double cost, seconds;
                if (Units.IsStructure(kind))
                {
                    var s = World.StructureStatsOf(kind);
                    cost = s.Cost;
                    seconds = s.BuildSeconds;
                }
                else
                {
                    var a = Airframes.Get(kind);
                    cost = a.Cost;
                    seconds = a.BuildSeconds;
                }
                var btn = Button_(buildBar.transform, "build." + kind,
                    new Vector2(0.15f + i * 0.085f, 0.12f), new Vector2(0.15f + (i + 1) * 0.085f - 0.008f, 0.88f),
                    Vector2.zero, Vector2.zero);
                var costText = Label(btn.transform, "cost", 11, Theme.Bright, TextAnchor.MiddleCenter, FontStyle.Bold);
                costText.rectTransform.anchorMin = new Vector2(0, 0.34f);
                costText.rectTransform.anchorMax = new Vector2(1, 0.78f);
                costText.text = HudStyle.JsNum(cost) + " cr";
                var secsText = Label(btn.transform, "secs", 10, Theme.Dim, TextAnchor.MiddleCenter);
                secsText.rectTransform.anchorMin = new Vector2(0, 0.05f);
                secsText.rectTransform.anchorMax = new Vector2(1, 0.4f);
                secsText.text = HudStyle.JsNum(seconds) + "s";
                var captured = kind;
                btn.onClick.AddListener(() =>
                {
                    if (Driver?.State != null)
                        Driver.Submit(new Command { PlayerId = 0, Kind = "build", BuildKind = captured });
                });
                buildButtons.Add((kind, btn, costText));
            }
        }

        private void BuildSelectionPanel()
        {
            selectionPanel = Panel(transform, "vz.selection", new Color(0.05f, 0.08f, 0.13f, 0.92f),
                new Vector2(0, 0), new Vector2(0, 0), new Vector2(12, 118), new Vector2(312, 430));
        }

        private void BuildRosterPanel()
        {
            rosterPanel = Panel(transform, "vz.roster", new Color(0.05f, 0.08f, 0.13f, 0.92f),
                new Vector2(0, 0), new Vector2(1, 0), new Vector2(12, 12), new Vector2(-348, 104));
            var layout = rosterPanel.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 8;
            layout.padding = new RectOffset(6, 6, 6, 6);
            layout.childForceExpandHeight = true;
            layout.childForceExpandWidth = false;
        }

        private void BuildMinimap()
        {
            minimapPanel = Panel(transform, "vz.minimap", new Color(0.05f, 0.08f, 0.13f, 0.92f),
                new Vector2(1, 1), new Vector2(1, 1), new Vector2(-336, -248), new Vector2(-12, -12));
            var label = Label(minimapPanel.transform, "label", 9, Theme.Dim, TextAnchor.UpperLeft);
            label.rectTransform.anchorMin = new Vector2(0.03f, 0.9f);
            label.rectTransform.anchorMax = Vector2.one;
            label.text = "TACTICAL MAP";
            var rawGo = new GameObject("raw");
            rawGo.transform.SetParent(minimapPanel.transform, false);
            minimapImage = rawGo.AddComponent<RawImage>();
            minimapImage.GetComponent<RectTransform>().anchorMin = new Vector2(0.03f, 0.03f);
            minimapImage.GetComponent<RectTransform>().anchorMax = new Vector2(0.97f, 0.86f);
        }

        private void BuildAlerts()
        {
            alertPanel = Panel(transform, "vz.alerts", new Color(0.02f, 0.04f, 0.07f, 0.88f),
                new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(-160, -110), new Vector2(160, -62));
            alertPanel.AddComponent<Outline>().effectColor = new Color(0xe8 / 255f, 0xd2 / 255f, 0x4b / 255f, 0.5f);
            alertTexts = new Text[3];
            for (var i = 0; i < 3; i++)
            {
                var t = Label(alertPanel.transform, "alert" + i, 12, HudStyle.Warn, TextAnchor.MiddleCenter);
                t.rectTransform.anchorMin = new Vector2(0, 0.75f) - new Vector2(0, i * 0.33f);
                t.rectTransform.anchorMax = new Vector2(1, 0.97f) - new Vector2(0, i * 0.33f);
                alertTexts[i] = t;
            }
        }

        private void BuildBanner()
        {
            banner = Label(transform, "vz.banner", 30, Theme.Accent, TextAnchor.MiddleCenter, FontStyle.Bold);
            banner.rectTransform.anchorMin = new Vector2(0.5f, 1);
            banner.rectTransform.anchorMax = new Vector2(0.5f, 1);
            banner.rectTransform.offsetMin = new Vector2(-420, -76);
            banner.rectTransform.offsetMax = new Vector2(420, -20);
            banner.gameObject.SetActive(false);
        }

        private void SetMatchChrome(bool visible)
        {
            foreach (var go in new[] { topBar, buildBar, selectionPanel, rosterPanel, minimapPanel, alertPanel })
                go.SetActive(visible);
        }

        // --- per-tick refresh (10 Hz HUD-grade, like the React loop) -------------

        private void Update()
        {
            var state = Driver != null ? Driver.State : null;
            if (state == null)
            {
                if (!picker.activeSelf) picker.SetActive(true);
                SetMatchChrome(false);
                return;
            }
            if (picker.activeSelf) picker.SetActive(false);
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + World.Dt;

            switch (state.Winner)
            {
                case WinnerState.None:
                    banner.gameObject.SetActive(false);
                    SetMatchChrome(true);
                    break;
                case WinnerState.Draw:
                    ShowBanner("STALEMATE", SideColorOf(0));
                    return;
                default:
                    ShowBanner(state.Winner == WinnerState.Player0 ? "VICTORY" : "DEFEAT",
                        SideColorOf(state.Winner == WinnerState.Player0 ? 0 : 1));
                    return;
            }

            var hud = Hud.HudViewOf(state, 0, Selected);
            creditsText.text = HudStyle.CreditsLabel(hud.Credits);
            incomeText.text = "+" + HudStyle.JsNum(HudStyle.jsRound(hud.Income)) + "/s";
            timerText.text = HudStyle.TimerLabel(state.Tick);
            countText.text = hud.Roster.Count + " UNITS";
            queueText.text = "queue: " + hud.Queue.Items;
            foreach (var (kind, btn, costText) in buildButtons)
            {
                var cost = Units.IsStructure(kind) ? World.StructureStatsOf(kind).Cost : Airframes.Get(kind).Cost;
                var affordable = hud.Credits >= cost;
                btn.interactable = affordable;
                costText.color = ColorOf(affordable ? Theme.Bright : Theme.Hex("#54688a"));
            }
            RefreshRoster(hud);
            RefreshSelection(hud);
            var feed = Hud.AlertView(state); // this tick's events; Merge dedupes replays
            var merged = AlertFeed.Merge(alertFeed, feed);
            // Merge returns the previous list itself when nothing changed — don't clear it
            if (!ReferenceEquals(merged, alertFeed))
            {
                alertFeed.Clear();
                foreach (var a in merged) alertFeed.Add(a);
            }
            RefreshAlerts();
            var mini = Hud.MinimapViewOf(state, 0);
            RefreshMinimap(mini, state.Tick);
        }

        private static Color SideColorOf(int owner)
        {
            return new Color(
                (float)Theme.Hex(Theme.SideColorHex(owner)).R,
                (float)Theme.Hex(Theme.SideColorHex(owner)).G,
                (float)Theme.Hex(Theme.SideColorHex(owner)).B, 1);
        }

        private void ShowBanner(string text, Color color)
        {
            banner.gameObject.SetActive(true);
            banner.text = text;
            banner.color = color;
            SetMatchChrome(false);
        }

        // --- roster ---------------------------------------------------------------

        private void RefreshRoster(HudView hud)
        {
            var seen = new HashSet<int>();
            foreach (var r in hud.Roster)
            {
                seen.Add(r.Id);
                if (!rosterCards.TryGetValue(r.Id, out var card)) card = NewCard(rosterPanel.transform, "roster." + r.Id, r.Id);
                UpdateCard(card, r);
            }
            CollectStale(rosterCards, seen);
        }

        private void CollectStale(Dictionary<int, GameObject> pool, HashSet<int> seen)
        {
            var stale = new List<int>();
            foreach (var kv in pool)
            {
                if (!seen.Contains(kv.Key)) stale.Add(kv.Key);
            }
            foreach (var id in stale)
            {
                Destroy(pool[id]);
                pool.Remove(id);
            }
        }

        private GameObject NewCard(Transform parent, string name, int id)
        {
            var go = Panel(parent, name, new Color(0x10 / 255f, 0x1c / 255f, 0x2c / 255f, 1f),
                Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            var le = go.AddComponent<LayoutElement>();
            le.minWidth = 210;
            le.minHeight = 60;
            le.preferredWidth = 210;
            var btn = go.AddComponent<Button>();
            btn.onClick.AddListener(() =>
            {
                Selected.Clear();
                Selected.Add(id);
            });
            rosterCards[id] = go;
            return go;
        }

        private void UpdateCard(GameObject card, RosterEntry r)
        {
            EnsureChild(card, "header", 12, TextAnchor.MiddleLeft, FontStyle.Bold, new Vector2(0, 0.68f), new Vector2(1, 0.95f),
                out var headerText);
            var isSel = Selected.Contains(r.Id);
            var aliveCount = r.AliveCount.HasValue && r.AliveCount.Value > 0 && r.Kind == Kinds.Drone;
            headerText.text = r.Name + (aliveCount ? " " + r.AliveCount.Value + "/12" : "");
            headerText.color = ColorOf(isSel ? Theme.Accent : Theme.Bright);
            EnsureChild(card, "state", 10, TextAnchor.UpperRight, FontStyle.Normal, new Vector2(0.5f, 0.68f), new Vector2(0.98f, 0.95f),
                out var stateText);
            stateText.text = r.Docked ? "DOCK" : r.Jammed == true ? "JAM" : "";
            stateText.color = ColorOf(r.Jammed == true ? HudStyle.Warn : Theme.Dim);
            EnsureBar(card, "hp.back", "hp.fill", new Vector2(0.02f, 0.54f), new Vector2(0.98f, 0.66f),
                HudStyle.HpFracColor(r.HpFrac), (float)System.Math.Max(0, r.HpFrac));
            EnsureChild(card, "stats", 10, TextAnchor.MiddleLeft, FontStyle.Normal, new Vector2(0.02f, 0.28f), new Vector2(1, 0.5f),
                out var statsText);
            statsText.text = HudStyle.RosterStatsLabel(r.Stats);
            statsText.color = ColorOf(Theme.Dim);
            EnsureChild(card, "order", 10, TextAnchor.MiddleLeft, FontStyle.Normal, new Vector2(0.02f, 0.05f), new Vector2(1, 0.26f),
                out var orderText);
            orderText.text = r.OrderLabel;
            orderText.color = ColorOf(Theme.Hex("#9db4cc"));
        }

        private void EnsureChild(GameObject parent, string name, int size, TextAnchor align, FontStyle style,
            Vector2 anchorMin, Vector2 anchorMax, out Text text)
        {
            var child = parent.transform.Find(name);
            if (child == null)
            {
                text = Label(parent.transform, name, size, Theme.Text, align, style);
                text.rectTransform.anchorMin = anchorMin;
                text.rectTransform.anchorMax = anchorMax;
            }
            else
            {
                text = child.GetComponent<Text>();
            }
        }

        /** HP bar: dark back plate + a left-anchored colored fill scaled by hpFrac. */
        private void EnsureBar(GameObject parent, string backName, string fillName,
            Vector2 anchorMin, Vector2 anchorMax, Rgb fillRgb, float frac)
        {
            var backT = parent.transform.Find(backName);
            GameObject back;
            if (backT == null)
            {
                back = new GameObject(backName);
                back.transform.SetParent(parent.transform, false);
                var backImg = back.AddComponent<Image>();
                backImg.color = ColorOf(Theme.Hex("#12212f"));
                var backRect = (RectTransform)back.transform;
                backRect.anchorMin = anchorMin;
                backRect.anchorMax = anchorMax;
                backRect.sizeDelta = Vector2.zero;
            }
            else back = backT.gameObject;
            var fillT = back.transform.Find(fillName);
            Image fill;
            if (fillT == null)
            {
                fill = new GameObject(fillName).AddComponent<Image>();
                fill.transform.SetParent(back.transform, false);
                ((RectTransform)fill.transform).sizeDelta = Vector2.zero;
            }
            else fill = fillT.GetComponent<Image>();
            var rect = (RectTransform)fill.transform;
            rect.anchorMin = new Vector2(0, 0.01f);
            rect.anchorMax = new Vector2(frac, 0.99f);
            fill.color = ColorOf(fillRgb);
        }

        // --- selection ---------------------------------------------------------------

        private void RefreshSelection(HudView hud)
        {
            var seen = new HashSet<int>();
            var slot = 0;
            foreach (var s in hud.Selection)
            {
                seen.Add(s.Id);
                if (!selectionCards.TryGetValue(s.Id, out var card)) card = NewSelectionCard(s.Id);
                UpdateSelectionCard(card, s, slot);
                slot++;
            }
            CollectStale(selectionCards, seen);
        }

        private GameObject NewSelectionCard(int id)
        {
            var go = new GameObject("sel." + id);
            go.transform.SetParent(selectionPanel.transform, false);
            var rect = go.AddComponent<RectTransform>();
            selectionCards[id] = go;
            // four formation buttons (§8.4), drone-squads only
            for (var i = 0; i < Formations.Length; i++)
            {
                var f = Formations[i];
                var btn = Button_(go.transform, "form." + f,
                    new Vector2(i * 0.252f, 0), new Vector2((i + 1) * 0.252f - 0.008f, 0.16f), Vector2.zero, Vector2.zero);
                var fl = Label(btn.transform, "fl", 9, Theme.Text, TextAnchor.MiddleCenter);
                fl.rectTransform.anchorMin = Vector2.zero;
                fl.rectTransform.anchorMax = Vector2.one;
                var label = f.ToUpperInvariant().Replace("ECHELON", "ECH.");
                fl.text = label;
                btn.onClick.AddListener(() => SubmitFormation(id, f));
            }
            return go;
        }

        private void UpdateSelectionCard(GameObject card, SelectionEntry s, int slot)
        {
            var rect = (RectTransform)card.transform;
            var y1 = 0.96f - slot * 0.3f;
            rect.anchorMin = new Vector2(0.03f, y1 - 0.27f);
            rect.anchorMax = new Vector2(0.97f, y1);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var squad = s.AliveCount.HasValue && s.AliveCount.Value > 0 && s.Kind == Kinds.Drone;
            EnsureChild(card, "label", 12, TextAnchor.MiddleLeft, FontStyle.Bold,
                new Vector2(0, 0.72f), new Vector2(1, 0.95f), out var label);
            label.text = Hud.KindLabel(s.Kind) + (squad ? " " + s.AliveCount.Value + "/12" : "");
            EnsureChild(card, "state", 9, TextAnchor.UpperRight, FontStyle.Normal,
                new Vector2(0.5f, 0.72f), new Vector2(1, 0.9f), out var stateText);
            stateText.text = s.Docked ? "DOCKED" : s.Jammed == true ? "JAMMED" : "";
            stateText.color = ColorOf(s.Jammed == true ? HudStyle.Warn : Theme.Dim);
            EnsureBar(card, "hp.back", "hp.fill", new Vector2(0, 0.5f), new Vector2(1, 0.66f),
                HudStyle.HpFracColor(s.HpFrac), (float)System.Math.Max(0, s.HpFrac));
            EnsureChild(card, "order", 10, TextAnchor.MiddleLeft, FontStyle.Normal,
                new Vector2(0, 0.22f), new Vector2(1, 0.44f), out var orderText);
            orderText.text = s.OrderLabel;
            orderText.color = ColorOf(Theme.Dim);
            var shown = s.Kind == Kinds.Drone && !s.Docked;
            label.gameObject.SetActive(true);
            for (var i = 0; i < Formations.Length; i++)
            {
                var formT = card.transform.Find("form." + Formations[i]);
                if (formT == null) continue;
                var btn = formT.GetComponent<Button>();
                btn.interactable = shown;
                formT.gameObject.SetActive(squad || shown);
            }
        }

        /// <summary>§8.4: a shape switch is immediate and per-squadron — one command each.</summary>
        private void SubmitFormation(int id, string formation)
        {
            if (Driver?.State == null) return;
            Driver.Submit(new Command
            {
                PlayerId = 0,
                Kind = "setFormation",
                UnitIds = new List<int> { id },
                Formation = formation,
            });
        }

        // --- alerts + minimap ---------------------------------------------------------

        private void RefreshAlerts()
        {
            var start = alertFeed.Count > 3 ? alertFeed.Count - 3 : 0;
            for (var i = 0; i < 3; i++)
            {
                var shown = start + i;
                alertTexts[i].gameObject.SetActive(shown < alertFeed.Count);
                if (shown < alertFeed.Count) alertTexts[i].text = alertFeed[shown].Text;
            }
        }

        private void RefreshMinimap(MinimapView mini, int matchTick)
        {
            var px = MinimapModel.Paint(mini, matchTick);
            for (var i = 0; i < px.Length; i++)
            {
                var c = px[i];
                minimapBlit[i] = new Color32(
                    (byte)HudStyle.jsRound(c.R * 255),
                    (byte)HudStyle.jsRound(c.G * 255),
                    (byte)HudStyle.jsRound(c.B * 255), 255);
            }
            minimapTexture.SetPixels32(minimapBlit);
            minimapTexture.Apply(false);
        }
    }
}
