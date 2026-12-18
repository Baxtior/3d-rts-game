# Линия огня — прототип 3D RTS

Оригинальная 3D RTS для ПК о войнах настоящего и ближайшего будущего: умные отделения, укрытия, техника, база и экономика.
Концепция и план прототипа: [документ](https://claude.ai/artifact/Wz2NvwJbL5ryMmYViEows2).

## Что уже есть (неделя 1)

- Тестовая карта 400 × 400 м из примитивов: посёлок из 7 домов, лесополоса, камни, навигационная сетка.
- Игрок («Эгида», синие): отделение из 8 стрелков, расчёт из 4 пулемётчиков, БТР. Противник («Монолит», красные) пока стоит на месте.
- Камера RTS: движение, поворот, зум с изменением наклона.
- Выделение кликом и рамкой, группы на цифрах, приказ «двигаться» с построением.

## Управление

| Действие | Клавиши |
| --- | --- |
| Двигать камеру | WASD, стрелки или курсор у края экрана |
| Повернуть камеру | Q / E или зажатое колесо мыши |
| Приблизить / отдалить | Колесо мыши |
| Выделить | ЛКМ по юниту или рамка ЛКМ |
| Добавить к выделению | Shift + ЛКМ |
| Приказ двигаться | ПКМ по земле |
| Запомнить группу | Ctrl + 1…9 |
| Выбрать группу | 1…9 (Shift + цифра — добавить) |

## Как запустить

1. Установи [Unity Hub](https://unity.com/download) и через него **последнюю версию Unity 6 LTS**.
2. В Unity Hub создай проект по шаблону **Universal 3D** (URP). Папку назови, например, `LineOfFire`.
3. Закрой Unity и подключи этот репозиторий к папке проекта:
   ```bash
   cd путь/к/LineOfFire
   git init -b main
   git remote add origin https://github.com/Baxtior/line-of-fire-rts.git
   git fetch origin
   git checkout -f -B main origin/main
   ```
   Папка `Assets/LineOfFire` и файлы `.gitignore`, `README.md` появятся в проекте. Файлы шаблона Unity останутся на месте.
4. Открой проект в Unity. Проверь в **Window → Package Manager**, что установлены пакеты **AI Navigation** и **Input System**. Если какого-то нет, установи его из Unity Registry.
5. В меню выбери **Line of Fire → Create Test Battle Scene**. Сцена сохранится в `Assets/LineOfFire/Scenes/TestBattle.unity`.
6. Нажми **Play**.

После первого открытия Unity создаст файлы `.meta` и `ProjectSettings/`. Их нужно закоммитить: `git add -A && git commit -m "Unity project files"`.

## Устройство кода

```
Assets/LineOfFire/
  Scripts/
    Core/           GameInput (ввод для обоих Input System), Materials (цветные заглушки)
    CameraControl/  RtsCameraController
    Units/          Unit, Faction
    Selection/      SelectionManager (выделение, приказы, группы), MoveMarker
    Commands/       MoveCommand, CommandBus, Formation (расчёт построения)
    Bootstrap/      TestBattleBootstrap (собирает тестовую карту при запуске)
  Editor/           CreateTestSceneMenu (пункт меню для создания сцены)
```

Главное архитектурное решение: **интерфейс не двигает юнитов напрямую**. Он создаёт приказ (`MoveCommand`) только с данными: номер игрока, Id юнитов, точка. Приказ уходит в `CommandBus`. Сейчас шина выполняет приказ сразу, а для боя по локальной сети (недели 12–13 плана) она будет собирать приказы по тикам и выполнять их одинаково на обоих компьютерах.

## Шпаргалка Java → C#

| Java | C# в Unity |
| --- | --- |
| `package a.b;` | `namespace A.B { ... }` |
| `import` | `using` |
| getter/setter | свойства: `public int Id { get; private set; }` |
| `final` поле | `readonly` |
| `List<T>`, `Map<K,V>` | `List<T>`, `Dictionary<K,V>` |
| Конструктор объекта сцены | В Unity его не пишут: используют `Awake()` / `Start()` |
| `@Annotation` | `[Attribute]`, например `[SerializeField]` показывает приватное поле в инспекторе |
| `struct` нет | `struct` — значимый тип, копируется при присваивании (как `Vector3`) |

## Дальше по плану

Недели 3–4: стрельба, линия видимости, укрытия и туман войны.
