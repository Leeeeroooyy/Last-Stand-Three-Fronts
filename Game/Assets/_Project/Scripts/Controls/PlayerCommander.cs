using System;
using System.Collections.Generic;
using LastStand.Abilities;
using LastStand.Audio;
using LastStand.Core;
using LastStand.Heroes;
using LastStand.Match;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace LastStand.Controls
{
    /// <summary>
    /// Управление героем игрока в стиле Dota 2:
    /// ПКМ — идти/атаковать, Q/W/E/R — способности (ЛКМ — подтвердить, ПКМ/Esc — отмена),
    /// A + ЛКМ — атака с ходу, S — стоп, H — удерживать позицию. ЛКМ по юниту — выбрать его и посмотреть
    /// характеристики (панель <c>SelectedUnitView</c>), ЛКМ по земле или Esc — снять выбор.
    /// Клавиши физические (раскладка не важна).
    ///
    /// Герою ничего не приказывает напрямую: каждое действие — приказ через PlayerCommands (в сети он уйдёт
    /// на сервер). Здесь лишь заранее проверяется, допустим ли приказ, чтобы сразу показать ошибку.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class PlayerCommander : MonoBehaviour
    {
        private enum Mode
        {
            Normal,
            TargetAbility,
            AttackMove,
            TargetTeleport
        }

        [SerializeField] private Camera viewCamera;
        [SerializeField] private AbilityIndicator indicator;
        [SerializeField] private ClickMarker clickMarker;
        [SerializeField] private CursorSet cursors;
        [SerializeField] private float holdRepathInterval = 0.12f;

        private Unit hero;
        private HeroController controller;
        private HeroAbilities abilities;
        private Mode mode;
        private int pendingSlot = -1;
        private float nextRepath;

        public Unit HoveredUnit { get; private set; }

        /// <summary>Юнит, выбранный ЛКМ для просмотра характеристик (null — не выбран, показывается свой герой).</summary>
        public Unit SelectedUnit { get; private set; }
        /// <summary>Слот способности в режиме прицеливания (−1 — нет).</summary>
        public int TargetingSlot => mode == Mode.TargetAbility ? pendingSlot : -1;

        /// <summary>Игрок выбирает, куда телепортироваться свитком.</summary>
        public bool IsTargetingTeleport => mode == Mode.TargetTeleport;

        private HeroTeleport teleport;
        private readonly List<GameObject> teleportMarkers = new List<GameObject>(16);
        private readonly List<Vector3> teleportAnchors = new List<Vector3>(16);

        /// <summary>Сообщение игроку (ошибки приказов).</summary>
        public event Action<string> Notify;

        public static PlayerCommander Instance { get; private set; }

        private void Awake()
        {
            Instance = this;
            PlayerCommandExecutor.Rejected += OnCommandRejected;
            UiEscape.Register(ClearSelectionOnEscape);
            if (viewCamera == null)
                viewCamera = Camera.main;
        }

        private void OnDestroy()
        {
            PlayerCommandExecutor.Rejected -= OnCommandRejected;
            UiEscape.Unregister(ClearSelectionOnEscape);
            if (Instance == this) Instance = null;
            if (controller != null) controller.OrderError -= OnOrderError;
            if (cursors != null) cursors.ResetCursor();
        }

        private void Update()
        {
            MatchManager match = MatchManager.Instance;
            BindHero(match != null ? match.LocalHero : null);

            Mouse mouse = Mouse.current;
            Keyboard keyboard = Keyboard.current;
            if (mouse == null || keyboard == null || viewCamera == null)
                return;

            if ((match != null && match.Phase == MatchPhase.Ended) || GamePause.IsPaused)
            {
                CancelMode();
                HoveredUnit = null;
                if (cursors != null) cursors.Apply(CursorKind.Default);
                return;
            }

            Vector2 mousePos = mouse.position.ReadValue();
            Ray ray = viewCamera.ScreenPointToRay(mousePos);
            bool overUI = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            // Свой герой не перехватывает клики по врагам рядом с ним (кроме прицеливания союзной способностью).
            Unit ignore = mode == Mode.TargetAbility && TargetsAllies() ? null : hero;
            HoveredUnit = overUI ? null : UnitPicker.Pick(viewCamera, mousePos, ignore);
            UpdateSelection();

            if (hero == null)
            {
                UpdateCursor();
                return;
            }

            HandleHotkeys(keyboard);

            switch (mode)
            {
                case Mode.TargetAbility:
                    UpdateTargeting(mouse, ray, overUI);
                    break;
                case Mode.AttackMove:
                    UpdateAttackMove(mouse, ray, overUI);
                    break;
                case Mode.TargetTeleport:
                    UpdateTeleportTargeting(mouse, ray, overUI);
                    break;
                default:
                    UpdateNormal(mouse, ray, overUI);
                    break;
            }

            UpdateCursor();
        }

        private void BindHero(Unit unit)
        {
            if (unit == hero)
                return;
            if (controller != null)
                controller.OrderError -= OnOrderError;

            hero = unit;
            controller = unit != null ? unit.GetComponent<HeroController>() : null;
            abilities = unit != null ? unit.GetComponent<HeroAbilities>() : null;
            teleport = unit != null ? unit.GetComponent<HeroTeleport>() : null;
            if (controller != null)
                controller.OrderError += OnOrderError;
            CancelMode();
        }

        private void OnOrderError(string message) => Notify?.Invoke(message);

        /// <summary>Ошибка приказа, которую прислал сервер (сетевая игра: приказ проверяет сервер).</summary>
        public void ShowServerError(string message)
        {
            if (string.IsNullOrEmpty(message))
                return;
            Notify?.Invoke(message);
            GameAudio.PlayUi(error: true);
        }

        /// <summary>Приказ этого игрока отклонён исполнителем (в сети — сервером).</summary>
        private void OnCommandRejected(MatchPlayer player, string reason)
        {
            if (player == null || !player.IsLocal)
                return;
            Notify?.Invoke(reason);
            GameAudio.PlayUi(error: true);
        }

        // ---------- Клавиатура ----------

        private void HandleHotkeys(Keyboard kb)
        {
            // Esc: отменяет прицеливание, иначе закрывает открытое окно (магазин), иначе открывает меню паузы.
            if (kb.escapeKey.wasPressedThisFrame)
            {
                if (mode != Mode.Normal)
                    CancelMode();
                else if (!UiEscape.TryClose())
                {
                    GamePause.RequestToggle();
                    return;
                }
            }

            // Ctrl + клавиша способности — изучить способность за очко умений.
            bool learn = kb.ctrlKey.isPressed;
            for (int i = 0; i < HeroAbilities.SlotCount; i++)
                if (KeyBindings.Pressed(GameAction.Ability1 + i)) AbilityKey(i, learn);

            // Свиток телепортации: T — выбрать точку, T ещё раз — на базу (как в Dota).
            if (KeyBindings.Pressed(GameAction.Teleport))
            {
                if (mode == Mode.TargetTeleport) ConfirmTeleport(hero.Position, toFountain: true);
                else BeginTeleport();
            }

            if (KeyBindings.Pressed(GameAction.AttackMove) && hero.IsAlive)
            {
                mode = Mode.AttackMove;
                pendingSlot = -1;
            }
            if (KeyBindings.Pressed(GameAction.Stop))
            {
                CancelMode();
                PlayerCommands.Stop();
            }
            if (KeyBindings.Pressed(GameAction.Hold))
            {
                CancelMode();
                PlayerCommands.Hold();
            }
        }

        private void AbilityKey(int slot, bool learn)
        {
            if (learn) LearnAbility(slot);
            else BeginAbility(slot);
        }

        /// <summary>Изучить способность (Ctrl + клавиша или «+» над иконкой в HUD).</summary>
        public void LearnAbility(int slot)
        {
            HeroProgression progression = hero != null ? hero.GetComponent<HeroProgression>() : null;
            if (progression == null)
                return;
            string error = progression.LevelAbilityError(slot);
            if (error == null)
            {
                PlayerCommands.LearnAbility(slot);
                GameAudio.PlayUi(error: false);
                return;
            }
            Notify?.Invoke(error);
            GameAudio.PlayUi(error: true);
        }

        /// <summary>Сообщение игроку внизу экрана (ошибки магазина и т.п.).</summary>
        public void ShowMessage(string message) => Notify?.Invoke(message);

        /// <summary>Нажатие клавиши способности (также вызывается кликом по иконке в HUD).</summary>
        public void BeginAbility(int slot)
        {
            if (abilities == null || controller == null)
                return;

            AbilityCastError error = abilities.CanCast(slot);
            if (error != AbilityCastError.None)
            {
                Notify?.Invoke(HeroAbilities.ErrorText(error));
                return;
            }

            AbilityDefinition def = abilities[slot].Definition;
            if (def.targeting == AbilityTargeting.NoTarget)
            {
                CancelMode();
                PlayerCommands.Cast(slot, null, hero.Position);
                return;
            }

            if (GameSettings.QuickCast && TryQuickCast(slot, def))
                return;

            mode = Mode.TargetAbility;
            pendingSlot = slot;
            GameAudio.PlayUi(error: false);
        }

        /// <summary>Быстрое применение: цель — юнит или точка под курсором в момент нажатия клавиши.</summary>
        private bool TryQuickCast(int slot, AbilityDefinition def)
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || viewCamera == null)
                return false;
            Ray ray = viewCamera.ScreenPointToRay(mouse.position.ReadValue());
            if (def.targeting == AbilityTargeting.UnitTarget)
            {
                // Нет подходящей цели под курсором — переходим в обычное прицеливание.
                if (HoveredUnit == null || !def.IsValidTarget(hero, HoveredUnit))
                    return false;
                CancelMode();
                PlayerCommands.Cast(slot, HoveredUnit, HoveredUnit.Position);
                return true;
            }
            if (!TryGroundPoint(ray, out Vector3 point))
                return false;
            CancelMode();
            PlayerCommands.Cast(slot, null, point);
            return true;
        }

        /// <summary>Способность можно применить прямо сейчас (иначе — сообщение игроку).</summary>
        private bool CheckCast(int slot)
        {
            AbilityCastError error = abilities.CanCast(slot);
            if (error == AbilityCastError.None)
                return true;
            Notify?.Invoke(HeroAbilities.ErrorText(error));
            GameAudio.PlayUi(error: true);
            return false;
        }

        private bool TargetsAllies()
        {
            if (abilities == null || pendingSlot < 0)
                return false;
            AbilityDefinition def = abilities[pendingSlot].Definition;
            return def != null && def.targetTeam != TeamFilter.Enemies;
        }

        private void CancelMode()
        {
            mode = Mode.Normal;
            pendingSlot = -1;
            if (indicator != null) indicator.Hide();
            ClearTeleportMarkers();
        }

        // ---------- Свиток телепортации ----------

        /// <summary>Клавиша свитка или клик по его слоту: перейти к выбору точки.</summary>
        public void BeginTeleport()
        {
            if (hero == null || teleport == null)
                return;
            string error = teleport.UseError();
            if (error != null)
            {
                Notify?.Invoke(error);
                GameAudio.PlayUi(error: true);
                return;
            }
            CancelMode();
            mode = Mode.TargetTeleport;
            ShowTeleportMarkers();
            GameAudio.PlayUi(error: false);
        }

        /// <summary>Клик по карте или миникарте в режиме выбора: телепорт к ближайшей союзной постройке.</summary>
        public bool ConfirmTeleport(Vector3 point, bool toFountain = false)
        {
            if (mode != Mode.TargetTeleport || teleport == null)
                return false;
            string error = teleport.UseError();
            Vector3 landing = default;
            if (error == null && !teleport.TryFindDestination(point, toFountain, out landing, out _, out _))
                error = "No place to teleport to";
            CancelMode();
            if (error != null)
            {
                Notify?.Invoke(error);
                GameAudio.PlayUi(error: true);
                return true;
            }
            PlayerCommands.Teleport(point, toFountain);
            if (clickMarker != null) clickMarker.Show(landing, false);
            return true;
        }

        private void UpdateTeleportTargeting(Mouse mouse, Ray ray, bool overUI)
        {
            if (indicator != null) indicator.Hide();
            bool hasPoint = TryGroundPoint(ray, out Vector3 point);
            HighlightTeleportMarker(hasPoint ? point : hero.Position);

            if (mouse.rightButton.wasPressedThisFrame)
            {
                CancelMode();
                UpdateNormal(mouse, ray, overUI);
                return;
            }
            if (overUI || !mouse.leftButton.wasPressedThisFrame || !hasPoint)
                return;
            ConfirmTeleport(point);
        }

        private void ShowTeleportMarkers()
        {
            ClearTeleportMarkers();
            MatchManager match = MatchManager.Instance;
            GameObject prefab = match != null && match.Config != null ? match.Config.economy.teleportMarkerVfx : null;
            var units = UnitRegistry.All;
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u != null && u.IsAlive && u.Kind == UnitKind.Tower && u.Team == hero.Team)
                    teleportAnchors.Add(u.Position);
            }
            Transform spawn = match != null ? match.GetHeroSpawn(hero.Team) : null;
            if (spawn != null)
                teleportAnchors.Add(spawn.position);
            if (prefab == null)
                return;
            foreach (Vector3 a in teleportAnchors)
                teleportMarkers.Add(VfxPool.Spawn(prefab, AbilityEffects.OnGround(a) + Vector3.up * 0.08f, Quaternion.identity, 1f));
        }

        /// <summary>Метка постройки, к которой полетит герой, крупнее остальных.</summary>
        private void HighlightTeleportMarker(Vector3 point)
        {
            if (teleport == null || teleportMarkers.Count == 0)
                return;
            if (!teleport.TryFindDestination(point, false, out _, out Vector3 anchor, out _))
                return;
            for (int i = 0; i < teleportMarkers.Count && i < teleportAnchors.Count; i++)
            {
                GameObject m = teleportMarkers[i];
                if (m == null) continue;
                bool chosen = CombatMath.FlatDistance(teleportAnchors[i], anchor) < 0.5f;
                float target = chosen ? 1.6f : 1f;
                float s = Mathf.MoveTowards(m.transform.localScale.x, target, Time.unscaledDeltaTime * 4f);
                m.transform.localScale = new Vector3(s, s, s);
            }
        }

        private void ClearTeleportMarkers()
        {
            foreach (GameObject m in teleportMarkers)
                if (m != null) VfxPool.Release(m);
            teleportMarkers.Clear();
            teleportAnchors.Clear();
        }

        // ---------- Режимы ----------

        private void UpdateNormal(Mouse mouse, Ray ray, bool overUI)
        {
            if (indicator != null)
            {
                // Кольцо под врагом под курсором: видно, кого атакуешь, ещё до клика.
                if (HoveredUnit != null && CombatMath.IsEnemy(hero.Team, HoveredUnit.Team))
                    indicator.ShowHover(HoveredUnit, !HoveredUnit.IsInvulnerable);
                else
                    indicator.Hide();
            }
            if (overUI)
                return;

            // ЛКМ (как в Dota): по юниту — выбрать его и показать характеристики, по земле — снять выбор.
            if (mouse.leftButton.wasPressedThisFrame)
                Select(HoveredUnit);

            bool pressed = mouse.rightButton.wasPressedThisFrame;
            bool held = mouse.rightButton.isPressed && Time.unscaledTime >= nextRepath;
            if (!pressed && !held)
                return;
            nextRepath = Time.unscaledTime + holdRepathInterval;

            if (pressed && HoveredUnit != null && CombatMath.IsEnemy(hero.Team, HoveredUnit.Team) && !HoveredUnit.IsInvulnerable)
            {
                PlayerCommands.Attack(HoveredUnit);
                if (clickMarker != null) clickMarker.Show(HoveredUnit.Position, true);
                return;
            }

            if (controller.CurrentOrder == OrderType.AttackUnit && !pressed)
                return;

            if (TryGroundPoint(ray, out Vector3 point))
            {
                PlayerCommands.Move(point);
                if (pressed && clickMarker != null) clickMarker.Show(point, false);
            }
        }

        private void UpdateAttackMove(Mouse mouse, Ray ray, bool overUI)
        {
            if (indicator != null) indicator.ShowAttackRange(hero);

            if (mouse.rightButton.wasPressedThisFrame)
            {
                CancelMode();
                UpdateNormal(mouse, ray, overUI);
                return;
            }
            if (overUI || !mouse.leftButton.wasPressedThisFrame)
                return;

            if (HoveredUnit != null && CombatMath.IsEnemy(hero.Team, HoveredUnit.Team) && !HoveredUnit.IsInvulnerable)
            {
                PlayerCommands.Attack(HoveredUnit);
                if (clickMarker != null) clickMarker.Show(HoveredUnit.Position, true);
            }
            else if (TryGroundPoint(ray, out Vector3 point))
            {
                PlayerCommands.AttackMove(point);
                if (clickMarker != null) clickMarker.Show(point, true);
            }
            CancelMode();
        }

        private void UpdateTargeting(Mouse mouse, Ray ray, bool overUI)
        {
            AbilitySlot slot = abilities[pendingSlot];
            if (!slot.IsLearned)
            {
                CancelMode();
                return;
            }

            bool hasPoint = TryGroundPoint(ray, out Vector3 point);
            if (indicator != null && hasPoint)
                indicator.ShowAbility(hero, slot.Definition, slot.Level, point, HoveredUnit);

            if (mouse.rightButton.wasPressedThisFrame)
            {
                // Как в Dota: ПКМ отменяет прицеливание и сразу отдаёт обычный приказ.
                CancelMode();
                UpdateNormal(mouse, ray, overUI);
                return;
            }

            if (overUI || !mouse.leftButton.wasPressedThisFrame)
                return;

            AbilityDefinition def = slot.Definition;
            if (def.targeting == AbilityTargeting.UnitTarget)
            {
                if (HoveredUnit == null || !def.IsValidTarget(hero, HoveredUnit))
                {
                    Notify?.Invoke(HeroAbilities.ErrorText(AbilityCastError.InvalidTarget));
                    return;
                }
                if (!CheckCast(pendingSlot))
                    return;
                PlayerCommands.Cast(pendingSlot, HoveredUnit, HoveredUnit.Position);
                CancelMode();
                return;
            }

            if (!hasPoint || !CheckCast(pendingSlot))
                return;
            PlayerCommands.Cast(pendingSlot, null, point);
            CancelMode();
        }

        // ---------- Выбор юнита (ЛКМ) ----------

        /// <summary>Выбрать юнита для просмотра (null или свой герой — снять выбор).</summary>
        public void Select(Unit unit)
        {
            if (unit == hero)
                unit = null;
            if (unit == SelectedUnit)
                return;
            SelectedUnit = unit;
            if (unit != null)
                GameAudio.PlayUi(error: false);
        }

        /// <summary>Выбор снимается, когда юнит умер, исчез или скрылся в тумане войны.</summary>
        private void UpdateSelection()
        {
            Unit s = SelectedUnit;
            // s == null при s is not null — объект уже уничтожен.
            if (s is not null && (s == null || !s.IsAlive || !s.isActiveAndEnabled || !LastStand.Vision.FogOfWar.CanPlayerSee(s)))
                SelectedUnit = s = null;
            if (indicator != null)
                indicator.ShowSelection(s);
        }

        private bool ClearSelectionOnEscape()
        {
            if (SelectedUnit == null || mode != Mode.Normal)
                return false;
            SelectedUnit = null;
            return true;
        }

        private void UpdateCursor()
        {
            if (cursors == null)
                return;
            if (mode != Mode.Normal)
                cursors.Apply(CursorKind.Target);
            else if (HoveredUnit != null && hero != null && CombatMath.IsEnemy(hero.Team, HoveredUnit.Team))
                cursors.Apply(CursorKind.Attack);
            else
                cursors.Apply(CursorKind.Default);
        }

        private static bool TryGroundPoint(Ray ray, out Vector3 point)
        {
            point = default;
            if (!Physics.Raycast(ray, out RaycastHit hit, 600f, ~0, QueryTriggerInteraction.Ignore))
                return false;
            // Клик по лесу или постройке — идём к ближайшей проходимой точке.
            if (NavMesh.SamplePosition(hit.point, out NavMeshHit navHit, 6f, NavMesh.AllAreas) ||
                NavMesh.SamplePosition(hit.point, out navHit, 30f, NavMesh.AllAreas))
            {
                point = navHit.position;
                return true;
            }
            point = hit.point;
            return true;
        }
    }
}
