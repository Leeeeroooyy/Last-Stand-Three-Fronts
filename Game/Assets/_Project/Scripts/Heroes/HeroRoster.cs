using System;
using UnityEngine;

namespace LastStand.Heroes
{
    /// <summary>
    /// Список героев для экрана выбора. Запись без HeroDefinition — заготовка будущего героя
    /// (показывается как «скоро»): дизайнер заполняет имя, роль и описание заранее.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Hero Roster", fileName = "HeroRoster")]
    public sealed class HeroRoster : ScriptableObject
    {
        [Serializable]
        public sealed class Entry
        {
            public HeroDefinition hero;
            [Tooltip("Для заготовок без HeroDefinition.")]
            public string name = "???";
            public string title = "";
            public HeroRole role;
            [TextArea(2, 4)] public string lore;
            [Tooltip("Портрет заготовки (у готового героя берётся из HeroDefinition).")]
            public Sprite portrait;

            public bool Available => hero != null && hero.prefab != null;
            public string Name => hero != null ? hero.heroName : name;
            public string Title => hero != null ? hero.title : title;
            public HeroRole Role => hero != null ? hero.role : role;
            public string Lore => hero != null && !string.IsNullOrEmpty(hero.lore) ? hero.lore : lore;
            public Sprite Portrait => hero != null && hero.cardPortrait != null ? hero.cardPortrait
                : hero != null && hero.portrait != null ? hero.portrait : portrait;
        }

        public Entry[] heroes = new Entry[0];
    }
}
