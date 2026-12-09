using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using LastStand.Map;
using LastStand.Match;
using LastStand.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LastStand.UI
{
    /// <summary>
    /// Лобби сетевой игры 3×3: две колонки (Dawn и Dusk) по три места, у каждого игрока — имя и герой.
    /// Игрок может перейти в другую команду и сменить героя; хост начинает матч. Панель собирается в коде
    /// по образцу кнопок и текста главного меню (префаб меню не меняется). Данные — NetworkSession.LobbyEntries.
    /// </summary>
    public sealed class LobbyView : MonoBehaviour
    {
        private static readonly Color DawnColor = new Color(1f, 0.76f, 0.38f);
        private static readonly Color DuskColor = new Color(0.74f, 0.45f, 1f);
        private static readonly Color Cream = new Color(0.933f, 0.878f, 0.761f);
        private static readonly Color Muted = new Color(0.66f, 0.71f, 0.78f, 0.7f);
        private static readonly Color Gold = new Color(0.988f, 0.898f, 0.69f);

        private CanvasGroup group;
        private TMP_Text info;
        private TMP_Text status;
        private readonly TMP_Text[] dawnSlots = new TMP_Text[NetworkSession.TeamSize];
        private readonly TMP_Text[] duskSlots = new TMP_Text[NetworkSession.TeamSize];
        private readonly Image[] dawnFrames = new Image[NetworkSession.TeamSize];
        private readonly Image[] duskFrames = new Image[NetworkSession.TeamSize];

        public CanvasGroup Group => group;
        public Button SwitchTeamButton { get; private set; }
        public Button ChangeHeroButton { get; private set; }
        public Button StartButton { get; private set; }
        public Button LeaveButton { get; private set; }

        private void OnEnable()
        {
            NetworkSession.LobbyChanged += Refresh;
            Refresh();
        }

        private void OnDisable() => NetworkSession.LobbyChanged -= Refresh;

        /// <summary>Собрать панель лобби (выключенной) под parent. buttonTemplate и textStyle — образцы из меню.</summary>
        public static LobbyView Create(Transform parent, Button buttonTemplate, TMP_Text textStyle)
        {
            var root = new GameObject("Lobby", typeof(RectTransform), typeof(CanvasGroup));
            root.layer = parent.gameObject.layer;
            var rt = (RectTransform)root.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            root.SetActive(false);

            var view = root.AddComponent<LobbyView>();
            view.group = root.GetComponent<CanvasGroup>();

            Image frameStyle = buttonTemplate != null ? buttonTemplate.GetComponent<Image>() : null;
            MakeImage(rt, "Panel", Vector2.zero, new Vector2(1000f, 620f), new Color(0.04f, 0.05f, 0.08f, 0.88f), frameStyle);

            MakeText(rt, "Title", textStyle, "LOBBY  ·  3 VS 3", new Vector2(0f, 255f), new Vector2(900f, 60f), 40f, Gold);
            view.info = MakeText(rt, "Info", textStyle, string.Empty, new Vector2(0f, 205f), new Vector2(940f, 34f), 17f, Muted);

            MakeText(rt, "DawnHeader", textStyle, "DAWN", new Vector2(-235f, 145f), new Vector2(420f, 44f), 30f, DawnColor);
            MakeText(rt, "DuskHeader", textStyle, "DUSK", new Vector2(235f, 145f), new Vector2(420f, 44f), 30f, DuskColor);
            for (int i = 0; i < NetworkSession.TeamSize; i++)
            {
                float y = 80f - i * 64f;
                view.dawnFrames[i] = MakeImage(rt, $"DawnSlot{i}", new Vector2(-235f, y), new Vector2(430f, 54f),
                    new Color(1f, 0.76f, 0.38f, 0.12f), frameStyle);
                view.dawnSlots[i] = MakeText(view.dawnFrames[i].rectTransform, "Text", textStyle, string.Empty,
                    Vector2.zero, new Vector2(410f, 48f), 20f, Cream);
                view.duskFrames[i] = MakeImage(rt, $"DuskSlot{i}", new Vector2(235f, y), new Vector2(430f, 54f),
                    new Color(0.74f, 0.45f, 1f, 0.12f), frameStyle);
                view.duskSlots[i] = MakeText(view.duskFrames[i].rectTransform, "Text", textStyle, string.Empty,
                    Vector2.zero, new Vector2(410f, 48f), 20f, Cream);
            }

            var buttonSize = new Vector2(210f, 60f);
            view.SwitchTeamButton = CloneButton(buttonTemplate, rt, "SwitchTeam", "SWITCH TEAM", new Vector2(-345f, -175f), buttonSize);
            view.ChangeHeroButton = CloneButton(buttonTemplate, rt, "ChangeHero", "CHANGE HERO", new Vector2(-115f, -175f), buttonSize);
            view.StartButton = CloneButton(buttonTemplate, rt, "StartGame", "START GAME", new Vector2(115f, -175f), buttonSize);
            view.LeaveButton = CloneButton(buttonTemplate, rt, "Leave", "LEAVE", new Vector2(345f, -175f), buttonSize);
            view.status = MakeText(rt, "Status", textStyle, string.Empty, new Vector2(0f, -250f), new Vector2(940f, 34f), 17f, Muted);
            return view;
        }

        /// <summary>Перерисовать места игроков и кнопки по данным лобби.</summary>
        public void Refresh()
        {
            if (group == null)
                return;
            IReadOnlyList<NetProtocol.LobbyEntry> entries = NetworkSession.LobbyEntries;
            int localId = NetworkSession.LocalPlayerId;
            bool host = NetworkSession.IsServer;

            int dawn = 0, dusk = 0;
            TeamSide localTeam = TeamSide.Neutral;
            foreach (NetProtocol.LobbyEntry e in entries)
            {
                bool me = e.PlayerId == localId;
                if (me) localTeam = e.Team;
                if (e.Team == TeamSide.Dawn && dawn < dawnSlots.Length)
                    Fill(dawnSlots[dawn], dawnFrames[dawn++], e, me);
                else if (e.Team == TeamSide.Dusk && dusk < duskSlots.Length)
                    Fill(duskSlots[dusk], duskFrames[dusk++], e, me);
            }
            for (int i = dawn; i < dawnSlots.Length; i++) Empty(dawnSlots[i], dawnFrames[i]);
            for (int i = dusk; i < duskSlots.Length; i++) Empty(duskSlots[i], duskFrames[i]);

            TeamSide other = localTeam == TeamSide.Dawn ? TeamSide.Dusk : TeamSide.Dawn;
            int otherCount = other == TeamSide.Dawn ? dawn : dusk;
            SwitchTeamButton.interactable = localTeam != TeamSide.Neutral && otherCount < NetworkSession.TeamSize;
            ChangeHeroButton.interactable = localTeam != TeamSide.Neutral;
            StartButton.interactable = host && !NetworkSession.MatchStarted;
            SetLabel(StartButton, host ? "START GAME" : "WAITING...");

            info.SetText(host
                ? $"HOSTING ON PORT {MatchSetup.DefaultPort}  ·  FRIENDS JOIN BY IP: {LocalAddresses()}"
                : $"CONNECTED TO {MatchSetup.JoinAddress}  ·  THE HOST STARTS THE GAME");
            status.SetText(host
                ? $"{entries.Count} / {NetworkSession.MaxPlayers} PLAYERS  ·  ENTER — START  ·  ESC — CLOSE THE GAME"
                : $"{entries.Count} / {NetworkSession.MaxPlayers} PLAYERS  ·  ESC — LEAVE");
        }

        public void ShowStatus(string text)
        {
            if (status != null) status.SetText(text);
        }

        private static void Fill(TMP_Text text, Image frame, NetProtocol.LobbyEntry e, bool me)
        {
            string hero = string.IsNullOrEmpty(e.HeroName) ? "—" : e.HeroName.ToUpperInvariant();
            string name = string.IsNullOrEmpty(e.Name) ? $"PLAYER {e.PlayerId}" : e.Name.ToUpperInvariant();
            text.SetText(me ? $"{name} (YOU)  ·  <color=#FCE5B0>{hero}</color>" : $"{name}  ·  <color=#FCE5B0>{hero}</color>");
            text.color = me ? Gold : Cream;
            Color c = frame.color;
            c.a = me ? 0.3f : 0.18f;
            frame.color = c;
        }

        private static void Empty(TMP_Text text, Image frame)
        {
            text.SetText("OPEN SLOT");
            text.color = Muted;
            Color c = frame.color;
            c.a = 0.06f;
            frame.color = c;
        }

        /// <summary>IPv4-адреса этого компьютера в локальной сети (для подключения друзей).</summary>
        private static string LocalAddresses()
        {
            var list = new List<string>(4);
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;
                    foreach (UnicastIPAddressInformation a in ni.GetIPProperties().UnicastAddresses)
                        if (a.Address.AddressFamily == AddressFamily.InterNetwork && list.Count < 3)
                            list.Add(a.Address.ToString());
                }
            }
            catch (Exception)
            {
                // Нет доступа к сетевым интерфейсам (некоторые платформы) — просто не показываем.
            }
            return list.Count > 0 ? string.Join(", ", list) : "SEE YOUR NETWORK SETTINGS";
        }

        // ---------- Сборка интерфейса ----------

        private static Image MakeImage(RectTransform parent, string name, Vector2 position, Vector2 size, Color color, Image style)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
            var image = go.GetComponent<Image>();
            if (style != null && style.sprite != null)
            {
                image.sprite = style.sprite;
                image.type = style.type;
            }
            image.color = color;
            image.raycastTarget = name == "Panel";
            return image;
        }

        private static TMP_Text MakeText(RectTransform parent, string name, TMP_Text style, string value, Vector2 position,
            Vector2 size, float fontSize, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
            var text = go.AddComponent<TextMeshProUGUI>();
            if (style != null)
            {
                text.font = style.font;
                text.fontSharedMaterial = style.font != null ? style.font.material : style.fontSharedMaterial;
            }
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;
            text.SetText(value);
            return text;
        }

        private static Button CloneButton(Button source, RectTransform parent, string name, string label, Vector2 position, Vector2 size)
        {
            GameObject go = Instantiate(source.gameObject, parent);
            go.name = name;
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
            var button = go.GetComponent<Button>();
            button.onClick.RemoveAllListeners();
            TMP_Text text = go.GetComponentInChildren<TMP_Text>(true);
            if (text != null)
            {
                text.rectTransform.sizeDelta = new Vector2(size.x - 16f, size.y - 12f);
                text.enableAutoSizing = false;
                text.fontSize = 18f;
                text.SetText(label);
            }
            return button;
        }

        private static void SetLabel(Button button, string label)
        {
            TMP_Text text = button != null ? button.GetComponentInChildren<TMP_Text>(true) : null;
            if (text != null) text.SetText(label);
        }
    }
}
