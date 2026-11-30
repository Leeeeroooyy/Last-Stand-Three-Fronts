using System.Collections.Generic;
using LastStand.Core;
using LastStand.Creeps;
using LastStand.Heroes;
using LastStand.Map;
using LastStand.Match;
using LastStand.Vision;
using UnityEngine;
using UnityEngine.UI;

namespace LastStand.UI.Minimap
{
    /// <summary>
    /// Значки миникарты: герои, линейные и нейтральные крипы, постройки и лагеря нейтралов.
    /// Значки юнитов ведутся по UnitRegistry (Registered/Unregistered), объекты Image переиспользуются.
    /// Правила тумана: свои — всегда; чужие юниты — пока их видит команда игрока;
    /// чужие постройки — после разведки, приглушённо вне обзора; лагерь — после разведки,
    /// скрыт, если сейчас виден и пуст. Без аллокаций в кадре.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MinimapIconLayer : MonoBehaviour
    {
        // Размеры при миникарте 272 пикс. холста.
        private const float PlayerHeroSize = 14f;
        private const float HeroSize = 12f;
        private const float HeroFillFraction = 0.66f;
        private const float CreepSize = 5f;
        private const float TowerSize = 10f;
        private const float BarracksSize = 8f;
        private const float AncientSize = 16f;
        private const float CampSize = 9f;
        private const float RememberedAlpha = 0.45f;
        private const float CampRetryInterval = 1f;
        private const float MoveEpsilon = 0.05f;

        private enum IconKind { Hero, Creep, Tower, Barracks, Ancient }

        private sealed class Icon
        {
            public RectTransform Rect;
            public Image Fill;
            public Image Ring;      // только у героев
            public Unit Unit;
            public IconKind Kind;
            public TeamSide Team;
            public bool IsPlayer;
            public bool Shown;
            public float Alpha = 1f;
            public HeroDefinition Definition;
            public int Index;
        }

        private sealed class CampIcon
        {
            public NeutralCamp Camp;
            public RectTransform Rect;
            public Image Image;
            public bool Shown;
        }

        private MinimapView view;
        private MinimapSprites sprites;
        private RectTransform campLayer;
        private RectTransform structureLayer;
        private RectTransform creepLayer;
        private RectTransform heroLayer;

        private readonly Dictionary<Unit, Icon> byUnit = new Dictionary<Unit, Icon>(128);
        private readonly List<Icon> active = new List<Icon>(128);
        private readonly Stack<Icon> heroPool = new Stack<Icon>(8);
        private readonly Stack<Icon> creepPool = new Stack<Icon>(64);
        private readonly Stack<Icon> structurePool = new Stack<Icon>(32);
        private readonly List<CampIcon> camps = new List<CampIcon>(16);

        private bool initialized;
        private bool campsReady;
        private float nextCampTry;
        private float scale = 1f;
        private Unit playerHero;

        /// <summary>Создать слои значков и взять юнитов, уже зарегистрированных в реестре.</summary>
        internal void Initialize(MinimapView owner, MinimapSprites shapes)
        {
            view = owner;
            sprites = shapes;
            var root = (RectTransform)transform;
            campLayer = Layer("Camps", root);
            structureLayer = Layer("Structures", root);
            creepLayer = Layer("Creeps", root);
            heroLayer = Layer("Heroes", root);
            initialized = true;
            Resync();
        }

        private void OnEnable()
        {
            UnitRegistry.Registered += OnRegistered;
            UnitRegistry.Unregistered += OnUnregistered;
            if (initialized) Resync();
        }

        private void OnDisable()
        {
            UnitRegistry.Registered -= OnRegistered;
            UnitRegistry.Unregistered -= OnUnregistered;
        }

        private void Resync()
        {
            for (int i = active.Count - 1; i >= 0; i--)
                Release(active[i]);
            IReadOnlyList<Unit> all = UnitRegistry.All;
            for (int i = 0; i < all.Count; i++)
                OnRegistered(all[i]);
        }

        private void OnRegistered(Unit unit)
        {
            if (!initialized || unit == null || byUnit.ContainsKey(unit))
                return;
            IconKind kind = KindOf(unit.Kind);
            Icon icon = Acquire(kind);
            icon.Unit = unit;
            icon.Kind = kind;
            icon.Team = unit.Team;
            icon.IsPlayer = false;
            icon.Alpha = 1f;
            icon.Definition = null;
            if (kind == IconKind.Hero)
            {
                var hero = unit.GetComponent<Hero>();
                icon.Definition = hero != null ? hero.Definition : null;
            }
            if (kind == IconKind.Tower || kind == IconKind.Ancient) icon.Fill.sprite = sprites.Diamond;
            else if (kind == IconKind.Barracks) icon.Fill.sprite = sprites.Square;
            ApplySize(icon);
            ApplyColors(icon);
            SetShown(icon, false);
            icon.Index = active.Count;
            active.Add(icon);
            byUnit.Add(unit, icon);
        }

        private void OnUnregistered(Unit unit)
        {
            if (unit != null && byUnit.TryGetValue(unit, out Icon icon))
                Release(icon);
        }

        private static IconKind KindOf(UnitKind kind)
        {
            switch (kind)
            {
                case UnitKind.Hero: return IconKind.Hero;
                case UnitKind.Tower: return IconKind.Tower;
                case UnitKind.Barracks: return IconKind.Barracks;
                case UnitKind.Ancient: return IconKind.Ancient;
                default: return IconKind.Creep;
            }
        }

        // ---------------- Обновление ----------------

        /// <summary>Обновить положение, цвет и видимость значков. mapScale — размер миникарты / 272.</summary>
        internal void Tick(float mapScale, TeamSide localTeam, FogOfWar fog)
        {
            if (!initialized) return;

            if (!Mathf.Approximately(mapScale, scale))
            {
                scale = mapScale;
                for (int i = 0; i < active.Count; i++) ApplySize(active[i]);
                for (int i = 0; i < camps.Count; i++) camps[i].Rect.sizeDelta = Vector2.one * (CampSize * scale);
            }

            MatchManager match = MatchManager.Instance;
            playerHero = match != null ? match.PlayerHero : null;

            for (int i = 0; i < active.Count; i++)
                TickIcon(active[i], localTeam, fog);

            if (!campsReady) TryCollectCamps(match);
            for (int i = 0; i < camps.Count; i++)
                TickCamp(camps[i], localTeam, fog);
        }

        private void TickIcon(Icon icon, TeamSide localTeam, FogOfWar fog)
        {
            Unit u = icon.Unit;
            if (u == null || !u.IsAlive)
            {
                SetShown(icon, false);
                return;
            }

            TeamSide team = u.Team;
            bool isPlayer = icon.Kind == IconKind.Hero && u == playerHero;
            if (team != icon.Team || isPlayer != icon.IsPlayer)
            {
                icon.Team = team;
                if (isPlayer != icon.IsPlayer)
                {
                    icon.IsPlayer = isPlayer;
                    ApplySize(icon);
                    if (isPlayer) icon.Rect.SetAsLastSibling(); // герой игрока поверх остальных
                }
                ApplyColors(icon);
            }
            if (icon.Kind == IconKind.Hero && icon.Definition == null)
            {
                // Определение героя могли назначить после регистрации — редкий случай, ищем до успеха.
                var hero = u.GetComponent<Hero>();
                if (hero != null && hero.Definition != null)
                {
                    icon.Definition = hero.Definition;
                    ApplyColors(icon);
                }
            }

            bool own = team == localTeam;
            bool show;
            float alpha = 1f;
            if (icon.Kind == IconKind.Hero || icon.Kind == IconKind.Creep)
            {
                show = own || FogOfWar.CanPlayerSee(u);
            }
            else if (own || fog == null || !fog.IsActive)
            {
                show = true;
            }
            else
            {
                Vector3 p = u.Position;
                show = fog.IsExplored(localTeam, p);
                if (show && !fog.IsVisible(localTeam, p)) alpha = RememberedAlpha;
            }

            SetShown(icon, show);
            if (!show) return;

            if (!Mathf.Approximately(alpha, icon.Alpha))
            {
                icon.Alpha = alpha;
                ApplyColors(icon);
            }
            Move(icon.Rect, view.WorldToMap(u.Position));
        }

        private void TickCamp(CampIcon camp, TeamSide localTeam, FogOfWar fog)
        {
            Vector3 center = camp.Camp.Center;
            bool explored = fog == null || fog.IsExplored(localTeam, center);
            bool visible = fog == null || fog.IsVisible(localTeam, center);
            bool show = explored && !(visible && camp.Camp.IsCleared);
            if (show != camp.Shown)
            {
                camp.Shown = show;
                camp.Rect.gameObject.SetActive(show);
            }
            if (show) Move(camp.Rect, view.WorldToMap(center));
        }

        private void TryCollectCamps(MatchManager match)
        {
            float now = Time.unscaledTime;
            if (now < nextCampTry || match == null) return;
            nextCampTry = now + CampRetryInterval;

            var manager = match.GetComponent<NeutralCampManager>();
            IReadOnlyList<NeutralCamp> list = manager != null ? manager.Camps : null;
            if (list == null || list.Count == 0) return;

            Color color = view.NeutralColor;
            for (int i = 0; i < list.Count; i++)
            {
                NeutralCamp c = list[i];
                if (c == null) continue;
                Image image = NewImage("Camp" + i, campLayer, sprites.SquareOutline, color);
                image.rectTransform.sizeDelta = Vector2.one * (CampSize * scale);
                image.gameObject.SetActive(false);
                camps.Add(new CampIcon { Camp = c, Rect = image.rectTransform, Image = image });
            }
            campsReady = true;
        }

        private static void Move(RectTransform rt, Vector2 position)
        {
            Vector2 current = rt.anchoredPosition;
            if (Mathf.Abs(current.x - position.x) > MoveEpsilon || Mathf.Abs(current.y - position.y) > MoveEpsilon)
                rt.anchoredPosition = position;
        }

        private static void SetShown(Icon icon, bool shown)
        {
            if (icon.Shown == shown) return;
            icon.Shown = shown;
            icon.Rect.gameObject.SetActive(shown);
        }

        // ---------------- Вид значка ----------------

        private void ApplySize(Icon icon)
        {
            float size;
            switch (icon.Kind)
            {
                case IconKind.Hero: size = icon.IsPlayer ? PlayerHeroSize : HeroSize; break;
                case IconKind.Tower: size = TowerSize; break;
                case IconKind.Barracks: size = BarracksSize; break;
                case IconKind.Ancient: size = AncientSize; break;
                default: size = CreepSize; break;
            }
            icon.Rect.sizeDelta = Vector2.one * (size * scale);
        }

        private void ApplyColors(Icon icon)
        {
            Color team = view.TeamColor(icon.Team);
            Color fill = team;
            if (icon.Kind == IconKind.Hero)
            {
                fill = icon.Definition != null ? icon.Definition.accentColor : team;
                Color ring = icon.IsPlayer ? Color.white : team;
                ring.a = icon.Alpha;
                icon.Ring.color = ring;
            }
            fill.a = icon.Alpha;
            icon.Fill.color = fill;
        }

        // ---------------- Пулы ----------------

        private Icon Acquire(IconKind kind)
        {
            Stack<Icon> pool = PoolFor(kind);
            if (pool.Count > 0)
                return pool.Pop();

            var icon = new Icon();
            if (kind == IconKind.Hero)
            {
                // Кольцо (цвет команды / белое у игрока) снаружи, заливка цветом героя внутри.
                icon.Ring = NewImage("Hero", heroLayer, sprites.Ring, Color.white);
                icon.Rect = icon.Ring.rectTransform;
                icon.Fill = NewImage("Fill", icon.Rect, sprites.Disc, Color.white);
                RectTransform f = icon.Fill.rectTransform;
                f.anchorMin = Vector2.one * (0.5f - HeroFillFraction * 0.5f);
                f.anchorMax = Vector2.one * (0.5f + HeroFillFraction * 0.5f);
                f.sizeDelta = Vector2.zero;
                f.anchoredPosition = Vector2.zero;
            }
            else if (kind == IconKind.Creep)
            {
                icon.Fill = NewImage("Creep", creepLayer, sprites.Dot, Color.white);
                icon.Rect = icon.Fill.rectTransform;
            }
            else
            {
                icon.Fill = NewImage("Structure", structureLayer, sprites.Diamond, Color.white);
                icon.Rect = icon.Fill.rectTransform;
            }
            icon.Rect.gameObject.SetActive(false);
            return icon;
        }

        private void Release(Icon icon)
        {
            if (icon.Unit != null) byUnit.Remove(icon.Unit);
            else RemoveDestroyedKey(icon);

            int last = active.Count - 1;
            int index = icon.Index;
            if (index >= 0 && index <= last && active[index] == icon)
            {
                Icon moved = active[last];
                active[index] = moved;
                moved.Index = index;
                active.RemoveAt(last);
            }

            icon.Unit = null;
            icon.Definition = null;
            icon.Index = -1;
            SetShown(icon, false);
            PoolFor(icon.Kind).Push(icon);
        }

        private void RemoveDestroyedKey(Icon icon)
        {
            // Юнит уничтожен без OnDisable (не должно случаться) — убираем ключ перебором.
            foreach (KeyValuePair<Unit, Icon> pair in byUnit)
            {
                if (pair.Value != icon) continue;
                byUnit.Remove(pair.Key);
                return;
            }
        }

        private Stack<Icon> PoolFor(IconKind kind)
        {
            if (kind == IconKind.Hero) return heroPool;
            if (kind == IconKind.Creep) return creepPool;
            return structurePool;
        }

        // ---------------- Построение ----------------

        private static RectTransform Layer(string name, RectTransform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        private static Image NewImage(string name, Transform parent, Sprite sprite, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            var image = go.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }
    }
}
