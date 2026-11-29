# Last Stand Three Fronts

![Last Stand Three Fronts](LogoConcept/fullLogo.jpg)

Командная MOBA в стиле Dota 2 на Unity: три линии, лес, башни и волны крипов. Концепция — в [High-concept](High-concept/LastStandHighConcept.docx).

## Как открыть

1. Установить **Unity 6000.6.7f1** (URP) через Unity Hub.
2. В Hub: **Add → Add project from disk** → папка `Game`.
3. Открыть сцену `Assets/_Project/Scenes/Map_ThreeFronts.unity` и нажать Play.

Карта и игровые ассеты собираются генераторами в меню **Last Stand**:

- `Map ▸ Generate Three Fronts Map` — пересоздать карту (террейн, линии, базы, NavMesh);
- `Gameplay ▸ Build All (assets + scene)` — пересобрать героя, крипов, эффекты, HUD и поставить геймплей в сцену;
- `Gameplay ▸ Setup Scene Only` — только расставить геймплей в текущей сцене.

## Управление

| Клавиша | Действие |
|---|---|
| ПКМ | Идти / атаковать |
| Q W E R | Способности (ЛКМ — применить, ПКМ / Esc — отмена) |
| A + ЛКМ | Атака с ходу |
| S / H | Стоп / удерживать позицию |
| Стрелки, край экрана, СКМ | Камера |
| Колесо | Зум |
| Space | Камера на героя |

Читы (только редактор и отладочные сборки): **F5** — полное здоровье и сброс перезарядок, **F6** — убить своего героя, **F9** / **F10** — разрушить вражеский / свой Ancient.

## Структура

```
Game/Assets/_Project/
  Scripts/   игровой код (Core, Heroes, Abilities, Creeps, Structures, Match, Controls, UI)
  Editor/    генераторы карты и игровых ассетов
  Data/      ScriptableObject: герои, способности, крипы, MatchConfig
  Prefabs/   постройки, юниты, эффекты, HUD
  Art/       шрифты, текстуры, иконки, сгенерированные меши и материалы
```

Баланс матча (волны, башни, фонтан, возрождение) настраивается в `Data/Gameplay/MatchConfig.asset`.
