import type { Locale } from '../i18n/translations';
import type { ControlProperty } from '../types';
import type { ResolvedCatalog } from './xamlCatalog';

export interface PropertyDoc {
  title: string;
  description: string;
  format?: string;
  examples?: string[];
  enumValues?: string[];
}

interface LocalizedDocText {
  title: string;
  description: string;
  format?: string;
}

interface BilingualDocEntry {
  en: LocalizedDocText;
  ru: LocalizedDocText;
  examples?: string[];
}

const KNOWN_DOCS: Record<string, BilingualDocEntry> = {
  // === Identity & XAML ===
  Name: {
    en: {
      title: 'Control name (C# reference)',
      description:
        'Unique identifier within this XAML file. With [GenerateTypedNameReferences], a matching field is generated in .xaml.cs for code access.',
      format: 'Letters, digits, and underscores; starts with a letter (PascalCase).',
    },
    ru: {
      title: 'Имя элемента (в C#)',
      description:
        'Уникальное имя контрола в этом файле. При наличии [GenerateTypedNameReferences] в .xaml.cs автоматически создаётся одноимённое поле для доступа из кода.',
      format: 'Латинские буквы, цифры и _, начинается с буквы (PascalCase).',
    },
    examples: ['SubmitButton', 'StatusLabel', 'ItemsContainer'],
  },
  Access: {
    en: {
      title: 'Access modifier',
      description:
        'Visibility of the generated field in the paired .xaml.cs (use Public to access the control from BoundUserInterface).',
      format: 'Public, Internal, Protected, or Private.',
    },
    ru: {
      title: 'Модификатор доступа',
      description:
        'Определяет видимость сгенерированного поля контрола в парном .xaml.cs (например, Public нужен для доступа из BoundUserInterface).',
      format: 'Public, Internal, Protected или Private.',
    },
    examples: ['Public', 'Private'],
  },
  'x:Class': {
    en: {
      title: 'Code-behind class',
      description: 'Full C# class name (with namespace) linked to this XAML file.',
      format: 'Namespace.ClassName',
    },
    ru: {
      title: 'Класс code-behind',
      description: 'Полное имя C#-класса (с namespace), с которым связан этот .xaml файл.',
      format: 'Namespace.ClassName',
    },
    examples: ['Content.Client.Example.MyWindow'],
  },

  // === Sizes & Margins ===
  Margin: {
    en: {
      title: 'Outer margin',
      description:
        'Outer spacing between this control and neighboring elements or parent edges, in pixels.',
      format:
        'L T R B — Left, Top, Right, Bottom (space or comma separated). Accepts 1 number (all sides), 2 numbers (Horizontal Vertical), or 4 numbers (Left Top Right Bottom).',
    },
    ru: {
      title: 'Внешние отступы',
      description:
        'Отступы снаружи элемента от краёв родительского контейнера и соседних контролов в пикселях.',
      format:
        'L T R B — Лево, Верх, Право, Низ (через пробел или запятую). Можно задать 1 число (все стороны), 2 числа (Горизонталь Вертикаль) или 4 числа (Лево Верх Право Низ).',
    },
    examples: ['8', '8 4', '0 4 0 8'],
  },
  MinSize: {
    en: {
      title: 'Minimum size',
      description: 'Minimum width and height in pixels; the control will not shrink below this.',
      format: 'W H — Width and Height in pixels separated by a space.',
    },
    ru: {
      title: 'Минимальный размер',
      description: 'Минимальная ширина и высота, меньше которых контрол не сожмётся.',
      format: 'W H — Ширина и Высота в пикселях через пробел.',
    },
    examples: ['400 300', '120 32'],
  },
  SetSize: {
    en: {
      title: 'Fixed size',
      description: 'Explicit fixed width and height of the control in pixels.',
      format: 'W H — Width and Height in pixels separated by a space.',
    },
    ru: {
      title: 'Заданный размер',
      description: 'Принудительная фиксированная ширина и высота контрола в пикселях.',
      format: 'W H — Ширина и Высота в пикселях через пробел.',
    },
    examples: ['320 240', '48 48'],
  },
  MaxSize: {
    en: {
      title: 'Maximum size',
      description: 'Upper limit for the control width and height when expanding.',
      format: 'W H — Width and Height in pixels separated by a space.',
    },
    ru: {
      title: 'Максимальный размер',
      description: 'Ограничивает максимальную ширину и высоту контрола при растяжении.',
      format: 'W H — Ширина и Высота в пикселях через пробел.',
    },
    examples: ['600 400'],
  },
  MinWidth: {
    en: {
      title: 'Minimum width',
      description: 'Minimum width of the control in pixels.',
      format: 'Number (float) in pixels.',
    },
    ru: {
      title: 'Минимальная ширина',
      description: 'Минимальная ширина контрола в пикселях.',
      format: 'Число (float), в пикселях.',
    },
    examples: ['100', '240'],
  },
  MinHeight: {
    en: {
      title: 'Minimum height',
      description: 'Minimum height of the control in pixels.',
      format: 'Number (float) in pixels.',
    },
    ru: {
      title: 'Минимальная высота',
      description: 'Минимальная высота контрола в пикселях.',
      format: 'Число (float), в пикселях.',
    },
    examples: ['28', '120'],
  },
  SetWidth: {
    en: {
      title: 'Fixed width',
      description: 'Exact width of the control in pixels.',
      format: 'Number (float) in pixels.',
    },
    ru: {
      title: 'Фиксированная ширина',
      description: 'Точная ширина контрола в пикселях.',
      format: 'Число (float), в пикселях.',
    },
    examples: ['200', '336'],
  },
  SetHeight: {
    en: {
      title: 'Fixed height',
      description: 'Exact height of the control in pixels.',
      format: 'Number (float) in pixels.',
    },
    ru: {
      title: 'Фиксированная высота',
      description: 'Точная высота контрола в пикселях.',
      format: 'Число (float), в пикселях.',
    },
    examples: ['32', '180'],
  },
  MaxWidth: {
    en: {
      title: 'Maximum width',
      description: 'Upper limit for width in pixels.',
      format: 'Number (float) in pixels.',
    },
    ru: {
      title: 'Максимальная ширина',
      description: 'Верхний предел ширины контрола в пикселях.',
      format: 'Число (float), в пикселях.',
    },
    examples: ['500'],
  },
  MaxHeight: {
    en: {
      title: 'Maximum height',
      description: 'Upper limit for height in pixels.',
      format: 'Number (float) in pixels.',
    },
    ru: {
      title: 'Максимальная высота',
      description: 'Верхний предел высоты контрола в пикселях.',
      format: 'Число (float), в пикселях.',
    },
    examples: ['400'],
  },

  // === Layout & Alignment ===
  HorizontalExpand: {
    en: {
      title: 'Expand horizontally',
      description:
        'When True, the control takes available horizontal space inside its parent container (e.g. horizontal BoxContainer).',
      format: 'True or False.',
    },
    ru: {
      title: 'Растягивать по горизонтали',
      description:
        'Если True — элемент забирает доступное свободное место по ширине внутри родительского контейнера (например, горизонтального BoxContainer).',
      format: 'True или False.',
    },
    examples: ['True', 'False'],
  },
  VerticalExpand: {
    en: {
      title: 'Expand vertically',
      description:
        'When True, the control takes available vertical space inside its parent container (e.g. vertical BoxContainer).',
      format: 'True or False.',
    },
    ru: {
      title: 'Растягивать по вертикали',
      description:
        'Если True — элемент забирает доступное свободное место по высоте внутри родительского контейнера (например, вертикального BoxContainer).',
      format: 'True или False.',
    },
    examples: ['True', 'False'],
  },
  SizeFlagsStretchRatio: {
    en: {
      title: 'Stretch ratio',
      description:
        'Proportion of extra space given to this control among multiple expanding siblings (similar to CSS flex-grow).',
      format: 'Positive number (default 1). E.g. 2 takes twice as much space as 1.',
    },
    ru: {
      title: 'Вес растяжения',
      description:
        'Определяет пропорцию деления свободного места между несколькими элементами с HorizontalExpand/VerticalExpand (аналог flex-grow).',
      format: 'Положительное число (по умолчанию 1). Например, 2 займёт вдвое больше места, чем 1.',
    },
    examples: ['1', '2', '0.5'],
  },
  HorizontalAlignment: {
    en: {
      title: 'Horizontal alignment',
      description: 'Horizontal placement inside the area allocated to this control.',
      format: 'Stretch, Left, Center, or Right.',
    },
    ru: {
      title: 'Горизонтальное выравнивание',
      description: 'Как расположить контрол по горизонтали внутри выделенной ему области.',
      format: 'Stretch (растянуть), Left (слева), Center (по центру), Right (справа).',
    },
    examples: ['Center', 'Left', 'Right', 'Stretch'],
  },
  VerticalAlignment: {
    en: {
      title: 'Vertical alignment',
      description: 'Vertical placement inside the area allocated to this control.',
      format: 'Stretch, Top, Center, or Bottom.',
    },
    ru: {
      title: 'Вертикальное выравнивание',
      description: 'Как расположить контрол по вертикали внутри выделенной ему области.',
      format: 'Stretch (растянуть), Top (сверху), Center (по центру), Bottom (снизу).',
    },
    examples: ['Center', 'Top', 'Bottom', 'Stretch'],
  },

  // === Visibility, Styling & Input ===
  Visible: {
    en: {
      title: 'Visibility',
      description: 'Shows or hides the control. When False, it is not rendered and takes no space by default.',
      format: 'True or False.',
    },
    ru: {
      title: 'Видимость',
      description: 'Скрывает или показывает контрол. При False элемент не отображается и по умолчанию не занимает места.',
      format: 'True или False.',
    },
    examples: ['True', 'False'],
  },
  ReservesSpace: {
    en: {
      title: 'Reserve layout space',
      description: 'When True, the control keeps its layout space even when Visible="False".',
      format: 'True or False.',
    },
    ru: {
      title: 'Резервировать место',
      description: 'Если True, контрол продолжит занимать место в раскладке даже при Visible="False".',
      format: 'True или False.',
    },
    examples: ['True', 'False'],
  },
  StyleClasses: {
    en: {
      title: 'Style classes',
      description:
        'CSS-like class names from C# stylesheets that control background, borders, font, and colors.',
      format: 'One or more class names separated by spaces.',
    },
    ru: {
      title: 'Классы стилей',
      description:
        'Список CSS-подобных классов из C#-таблиц стилей сборки (определяют фон, рамки, шрифт, цвет).',
      format: 'Одно или несколько имён классов через пробел.',
    },
    examples: ['LabelHeading', 'BackgroundPanel', 'OpenRight Caution'],
  },
  StyleIdentifier: {
    en: {
      title: 'Style identifier',
      description: 'Unique ID for targeting this control in a Stylesheet (similar to #id in CSS).',
      format: 'String without spaces.',
    },
    ru: {
      title: 'Идентификатор стиля',
      description: 'Уникальный ID для точечного селектора в Stylesheet (аналог #id в CSS).',
      format: 'Строка без пробелов.',
    },
  },
  ToolTip: {
    en: {
      title: 'Tooltip text',
      description: 'Text displayed when hovering over this control.',
      format: "Localization key {Loc 'key'} or plain text.",
    },
    ru: {
      title: 'Всплывающая подсказка',
      description: 'Текст, появляющийся при наведении курсора на элемент.',
      format: "Ключ локализации {Loc 'ключ'} или обычная строка.",
    },
    examples: ["{Loc 'my-button-tooltip'}"],
  },
  TooltipDelay: {
    en: {
      title: 'Tooltip delay',
      description: 'Hover delay in seconds before showing ToolTip.',
      format: 'Number in seconds (float).',
    },
    ru: {
      title: 'Задержка подсказки',
      description: 'Через сколько секунд наведения показывать ToolTip.',
      format: 'Число в секундах (float).',
    },
    examples: ['0.5', '0'],
  },
  TrackingTooltip: {
    en: {
      title: 'Cursor-tracking tooltip',
      description: 'When True, the tooltip follows the mouse pointer.',
      format: 'True or False.',
    },
    ru: {
      title: 'Подсказка за курсором',
      description: 'Если True, всплывающая подсказка двигается вслед за указателем мыши.',
      format: 'True или False.',
    },
    examples: ['True', 'False'],
  },
  MouseFilter: {
    en: {
      title: 'Mouse filter',
      description:
        'Controls mouse event routing: Stop captures events; Pass handles and forwards to parent; Ignore makes the control click-through.',
      format: 'Stop, Pass, or Ignore.',
    },
    ru: {
      title: 'Фильтр мыши',
      description:
        'Управление перехватом кликов: Stop — перехватывает и не пускает дальше; Pass — обрабатывает и передаёт родителю; Ignore — полностью прозрачен для мыши.',
      format: 'Stop, Pass или Ignore.',
    },
    examples: ['Stop', 'Pass', 'Ignore'],
  },
  Modulate: {
    en: {
      title: 'Color modulation (with children)',
      description: 'Multiplies the color of this control and all its children (tinting / opacity).',
      format: 'HEX (#RRGGBB or #RRGGBBAA), color name (White, Red), or {x:Static ...}.',
    },
    ru: {
      title: 'Цветовой множитель (с детьми)',
      description: 'Умножает цвет этого контрола и всех его дочерних элементов на указанный цвет (тинтинг / прозрачность).',
      format: 'HEX (#RRGGBB или #RRGGBBAA), имя цвета (White, Red) или {x:Static ...}.',
    },
    examples: ['#FFFFFF', '#FFAA00', '#FFFFFF80'],
  },
  ModulateSelfOverride: {
    en: {
      title: 'Self color modulation',
      description: 'Tints only this control itself without affecting its children.',
      format: 'HEX (#RRGGBB or #RRGGBBAA) or named color.',
    },
    ru: {
      title: 'Цветовой множитель (только себя)',
      description: 'Окрашивает только сам контрол (его текстуру/фон), не затрагивая дочерние элементы.',
      format: 'HEX (#RRGGBB или #RRGGBBAA) или имя цвета.',
    },
    examples: ['#2A2E38', '#C8A46E'],
  },
  RectClipContent: {
    en: {
      title: 'Clip content to bounds',
      description: 'When True, child rendering outside this control rectangle is clipped (like CSS overflow: hidden).',
      format: 'True or False.',
    },
    ru: {
      title: 'Обрезать содержимое по границам',
      description: 'Если True, всё, что выходит за прямоугольник контрола, обрезается (аналог overflow: hidden).',
      format: 'True или False.',
    },
    examples: ['True', 'False'],
  },
  CanKeyboardFocus: {
    en: {
      title: 'Allow keyboard focus',
      description: 'Allows this control to receive keyboard input focus.',
      format: 'True or False.',
    },
    ru: {
      title: 'Фокус с клавиатуры',
      description: 'Разрешает контролу принимать ввод с клавиатуры.',
      format: 'True или False.',
    },
  },
  KeyboardFocusOnClick: {
    en: {
      title: 'Focus on click',
      description: 'Automatically grabs keyboard focus when clicked.',
      format: 'True or False.',
    },
    ru: {
      title: 'Фокус по клику',
      description: 'Автоматически передаёт клавиатурный фокус этому контролу при клике мышью.',
      format: 'True или False.',
    },
  },
  DefaultCursorShape: {
    en: {
      title: 'Cursor shape',
      description: 'Mouse cursor appearance when hovering over this control.',
      format: 'Control.CursorShape value (Arrow, Hand, IBeam, etc.).',
    },
    ru: {
      title: 'Форма курсора',
      description: 'Вид курсора мыши при наведении на элемент.',
      format: 'Значение Control.CursorShape (Arrow, Hand, IBeam и др.).',
    },
    examples: ['Hand', 'IBeam'],
  },
  AlwaysRender: {
    en: {
      title: 'Always render',
      description: 'Forces rendering even when outside the parent visible bounds.',
      format: 'True or False.',
    },
    ru: {
      title: 'Всегда рендерить',
      description: 'Отрисовывать контрол даже если он находится за пределами видимой области родителя.',
      format: 'True или False.',
    },
  },

  // === Windows ===
  Title: {
    en: {
      title: 'Window title',
      description: 'Title text shown in the window header bar.',
      format: "Prefer localization: {Loc 'ftl-key'}.",
    },
    ru: {
      title: 'Заголовок окна',
      description: 'Текст, отображаемый в верхней шапке окна.',
      format: "Рекомендуется через локализацию: {Loc 'ключ-из-ftl'}.",
    },
    examples: ["{Loc 'my-window-title'}"],
  },
  Resizable: {
    en: {
      title: 'Resizable window',
      description: 'Allows players to resize the window by dragging its edges.',
      format: 'True or False.',
    },
    ru: {
      title: 'Изменяемый размер',
      description: 'Разрешает игроку растягивать и сжимать окно за края.',
      format: 'True или False.',
    },
    examples: ['True', 'False'],
  },
  HeaderClass: {
    en: {
      title: 'Header style class',
      description: 'StyleClass applied to the window header panel.',
      format: 'Class name string.',
    },
    ru: {
      title: 'Класс стиля шапки',
      description: 'Имя StyleClass для верхней панели заголовка окна.',
      format: 'Строка имени класса.',
    },
  },
  TitleClass: {
    en: {
      title: 'Title style class',
      description: 'StyleClass applied to the window title label.',
      format: 'Class name string.',
    },
    ru: {
      title: 'Класс стиля заголовка',
      description: 'Имя StyleClass для текста заголовка окна.',
      format: 'Строка имени класса.',
    },
  },

  // === Containers ===
  Orientation: {
    en: {
      title: 'Layout orientation',
      description: 'Direction in which child controls are arranged.',
      format: 'Horizontal (left-to-right row) or Vertical (top-to-bottom column).',
    },
    ru: {
      title: 'Ориентация раскладки',
      description: 'В каком направлении выстраивать дочерние элементы внутри контейнера.',
      format: 'Horizontal (в строку слева направо) или Vertical (в столбец сверху вниз).',
    },
    examples: ['Vertical', 'Horizontal'],
  },
  SeparationOverride: {
    en: {
      title: 'Child spacing',
      description: 'Gap in pixels between adjacent children inside BoxContainer.',
      format: 'Integer in pixels.',
    },
    ru: {
      title: 'Зазор между элементами',
      description: 'Расстояние в пикселях между соседними дочерними элементами в BoxContainer.',
      format: 'Целое число в пикселях.',
    },
    examples: ['4', '8', '12'],
  },
  Columns: {
    en: {
      title: 'Column count',
      description: 'Number of columns in GridContainer. Children fill rows left-to-right.',
      format: 'Integer >= 1.',
    },
    ru: {
      title: 'Количество колонок',
      description: 'Число столбцов в сетке GridContainer. Элементы заполняют строки слева направо.',
      format: 'Целое число >= 1.',
    },
    examples: ['2', '3', '5'],
  },
  Rows: {
    en: {
      title: 'Row count',
      description: 'Maximum number of rows in GridContainer.',
      format: 'Integer >= 1.',
    },
    ru: {
      title: 'Количество строк',
      description: 'Максимальное число строк в сетке GridContainer.',
      format: 'Целое число >= 1.',
    },
    examples: ['2', '4'],
  },
  HSeparationOverride: {
    en: {
      title: 'Horizontal grid gap',
      description: 'Spacing in pixels between columns in GridContainer.',
      format: 'Integer in pixels.',
    },
    ru: {
      title: 'Горизонтальный зазор сетки',
      description: 'Отступ в пикселях между колонками в GridContainer.',
      format: 'Целое число в пикселях.',
    },
    examples: ['4', '8'],
  },
  VSeparationOverride: {
    en: {
      title: 'Vertical grid gap',
      description: 'Spacing in pixels between rows in GridContainer.',
      format: 'Integer in pixels.',
    },
    ru: {
      title: 'Вертикальный зазор сетки',
      description: 'Отступ в пикселях между строками в GridContainer.',
      format: 'Целое число в пикселях.',
    },
    examples: ['4', '8'],
  },
  HScrollEnabled: {
    en: {
      title: 'Horizontal scrolling',
      description: 'Enables or disables horizontal scrolling in ScrollContainer.',
      format: 'True or False.',
    },
    ru: {
      title: 'Горизонтальная прокрутка',
      description: 'Включает или отключает горизонтальный скролл в ScrollContainer.',
      format: 'True или False.',
    },
    examples: ['False', 'True'],
  },
  VScrollEnabled: {
    en: {
      title: 'Vertical scrolling',
      description: 'Enables or disables vertical scrolling in ScrollContainer.',
      format: 'True or False.',
    },
    ru: {
      title: 'Вертикальная прокрутка',
      description: 'Включает или отключает вертикальный скролл в ScrollContainer.',
      format: 'True или False.',
    },
    examples: ['True', 'False'],
  },
  ReserveScrollbarSpace: {
    en: {
      title: 'Reserve scrollbar space',
      description: 'Keeps space reserved for the scrollbar even when content fits without scrolling.',
      format: 'True or False.',
    },
    ru: {
      title: 'Место под полосу прокрутки',
      description: 'Оставлять ли отступ под скроллбар, даже когда содержимое помещается без прокрутки.',
      format: 'True или False.',
    },
  },
  TabsVisible: {
    en: {
      title: 'Show tab strip',
      description: 'Shows or hides the tab header buttons in TabContainer.',
      format: 'True or False.',
    },
    ru: {
      title: 'Показывать полосу вкладок',
      description: 'Скрывает или показывает верхние кнопки переключения вкладок в TabContainer.',
      format: 'True или False.',
    },
    examples: ['True', 'False'],
  },
  CurrentTab: {
    en: {
      title: 'Active tab index',
      description: 'Zero-based index of the initially selected tab.',
      format: 'Integer >= 0.',
    },
    ru: {
      title: 'Активная вкладка',
      description: 'Индекс открытой по умолчанию вкладки (нумерация с 0).',
      format: 'Целое число >= 0.',
    },
    examples: ['0', '1'],
  },

  // === Attached Properties ===
  'LayoutContainer.AnchorLeft': {
    en: {
      title: 'Left anchor (0..1)',
      description: 'Left edge position relative to LayoutContainer width: 0 = left, 0.5 = center, 1 = right.',
      format: 'Float from 0 to 1.',
    },
    ru: {
      title: 'Левый якорь (0..1)',
      description: 'Позиция левого края относительно ширины LayoutContainer: 0 — левый край, 0.5 — центр, 1 — правый край.',
      format: 'Число от 0 до 1.',
    },
    examples: ['0', '0.5'],
  },
  'LayoutContainer.AnchorTop': {
    en: {
      title: 'Top anchor (0..1)',
      description: 'Top edge position relative to LayoutContainer height: 0 = top, 0.5 = middle, 1 = bottom.',
      format: 'Float from 0 to 1.',
    },
    ru: {
      title: 'Верхний якорь (0..1)',
      description: 'Позиция верхнего края относительно высоты LayoutContainer: 0 — верх, 0.5 — середина, 1 — низ.',
      format: 'Число от 0 до 1.',
    },
    examples: ['0', '0.5'],
  },
  'LayoutContainer.AnchorRight': {
    en: {
      title: 'Right anchor (0..1)',
      description: 'Right edge position relative to LayoutContainer width (0 to 1).',
      format: 'Float from 0 to 1.',
    },
    ru: {
      title: 'Правый якорь (0..1)',
      description: 'Позиция правого края относительно ширины LayoutContainer (от 0 до 1).',
      format: 'Число от 0 до 1.',
    },
    examples: ['1', '0.5'],
  },
  'LayoutContainer.AnchorBottom': {
    en: {
      title: 'Bottom anchor (0..1)',
      description: 'Bottom edge position relative to LayoutContainer height (0 to 1).',
      format: 'Float from 0 to 1.',
    },
    ru: {
      title: 'Нижний якорь (0..1)',
      description: 'Позиция нижнего края относительно высоты LayoutContainer (от 0 до 1).',
      format: 'Число от 0 до 1.',
    },
    examples: ['1', '0.5'],
  },
  'LayoutContainer.MarginLeft': {
    en: {
      title: 'Left offset (px)',
      description: 'Left edge pixel offset from AnchorLeft.',
      format: 'Number in pixels (may be negative).',
    },
    ru: {
      title: 'Смещение слева (px)',
      description: 'Смещение левого края контрола в пикселях от его AnchorLeft.',
      format: 'Число в пикселях (может быть отрицательным).',
    },
    examples: ['0', '16', '-10'],
  },
  'LayoutContainer.MarginTop': {
    en: {
      title: 'Top offset (px)',
      description: 'Top edge pixel offset from AnchorTop.',
      format: 'Number in pixels (may be negative).',
    },
    ru: {
      title: 'Смещение сверху (px)',
      description: 'Смещение верхнего края контрола в пикселях от его AnchorTop.',
      format: 'Число в пикселях (может быть отрицательным).',
    },
    examples: ['0', '16'],
  },
  'LayoutContainer.MarginRight': {
    en: {
      title: 'Right offset (px)',
      description: 'Right edge pixel offset from AnchorRight.',
      format: 'Number in pixels.',
    },
    ru: {
      title: 'Смещение справа (px)',
      description: 'Смещение правого края контрола в пикселях от его AnchorRight.',
      format: 'Число в пикселях.',
    },
    examples: ['0', '-16'],
  },
  'LayoutContainer.MarginBottom': {
    en: {
      title: 'Bottom offset (px)',
      description: 'Bottom edge pixel offset from AnchorBottom.',
      format: 'Number in pixels.',
    },
    ru: {
      title: 'Смещение снизу (px)',
      description: 'Смещение нижнего края контрола в пикселях от его AnchorBottom.',
      format: 'Число в пикселях.',
    },
    examples: ['0', '-16'],
  },
  'LayoutContainer.Position': {
    en: {
      title: 'Position X Y',
      description: 'Absolute top-left coordinates inside LayoutContainer.',
      format: 'X Y in pixels separated by a space.',
    },
    ru: {
      title: 'Позиция X Y',
      description: 'Абсолютные координаты левого верхнего угла элемента внутри LayoutContainer.',
      format: 'X Y в пикселях через пробел.',
    },
    examples: ['10 20'],
  },
  'TabContainer.TabTitle': {
    en: {
      title: 'Tab title',
      description: 'Label displayed on this tab button in the parent TabContainer.',
      format: "Prefer {Loc 'tab-key'}.",
    },
    ru: {
      title: 'Название вкладки',
      description: 'Текст на кнопке этой вкладки в родительском TabContainer.',
      format: "Рекомендуется {Loc 'ключ-вкладки'}.",
    },
    examples: ["{Loc 'my-window-tab-main'}"],
  },
  'TabContainer.TabVisible': {
    en: {
      title: 'Tab visibility',
      description: 'Shows or hides this tab button in TabContainer.',
      format: 'True or False.',
    },
    ru: {
      title: 'Видимость вкладки',
      description: 'Показывать ли кнопку этой вкладки в шапке TabContainer.',
      format: 'True или False.',
    },
  },

  // === Text, Buttons & Inputs ===
  Text: {
    en: {
      title: 'Text content',
      description: 'Displayed text on a label/button, or initial text in an input field.',
      format: "For localized UI, use {Loc 'ftl-key'}.",
    },
    ru: {
      title: 'Текст',
      description: 'Отображаемый текст надписи, кнопки или начальное содержимое поля ввода.',
      format: "Для локализуемого UI пиши {Loc 'ключ-из-ftl'}.",
    },
    examples: ["{Loc 'my-button-text'}"],
  },
  PlaceHolder: {
    en: {
      title: 'Placeholder text',
      description: 'Faded hint text shown inside an empty LineEdit / TextEdit.',
      format: "Prefer {Loc 'placeholder-key'}.",
    },
    ru: {
      title: 'Текст-заполнитель',
      description: 'Полупрозрачная подсказка внутри пустого LineEdit / TextEdit до ввода текста.',
      format: "Рекомендуется {Loc 'ключ-подсказки'}.",
    },
    examples: ["{Loc 'search-placeholder'}"],
  },
  Editable: {
    en: {
      title: 'Editable',
      description: 'When False, text can be selected and copied but not modified.',
      format: 'True or False.',
    },
    ru: {
      title: 'Редактируемое поле',
      description: 'Если False, текст можно выделять и копировать, но нельзя изменять.',
      format: 'True или False.',
    },
    examples: ['True', 'False'],
  },
  ClipText: {
    en: {
      title: 'Clip overflowing text',
      description: 'Clips long text to the control width instead of expanding the control.',
      format: 'True or False.',
    },
    ru: {
      title: 'Обрезать длинный текст',
      description: 'Обрезает текст по ширине контрола вместо расширения самого контрола.',
      format: 'True или False.',
    },
    examples: ['True', 'False'],
  },
  Align: {
    en: {
      title: 'Alignment',
      description:
        'For Label: horizontal text alignment (Left/Center/Right/Fill). For BoxContainer: alignment of the child group (Begin/Center/End).',
      format: 'Choose a value from the dropdown.',
    },
    ru: {
      title: 'Выравнивание',
      description:
        'Для Label — выравнивание текста по горизонтали (Left/Center/Right/Fill). Для BoxContainer — прижатие группы детей (Begin/Center/End).',
      format: 'Выберите значение из списка.',
    },
    examples: ['Center', 'Left', 'Right'],
  },
  VAlign: {
    en: {
      title: 'Vertical text alignment',
      description: 'Vertical placement of text inside a Label.',
      format: 'Top, Center, Bottom, or Fill.',
    },
    ru: {
      title: 'Вертикальное выравнивание текста',
      description: 'Положение текста по вертикали внутри области Label.',
      format: 'Top, Center, Bottom или Fill.',
    },
    examples: ['Center', 'Top'],
  },
  TextAlign: {
    en: {
      title: 'Button text alignment',
      description: 'Horizontal text alignment inside Button or CheckBox.',
      format: 'Left, Center, Right, or Fill.',
    },
    ru: {
      title: 'Выравнивание текста в кнопке',
      description: 'Горизонтальное выравнивание надписи внутри Button или CheckBox.',
      format: 'Left, Center, Right или Fill.',
    },
    examples: ['Center', 'Left'],
  },
  FontColorOverride: {
    en: {
      title: 'Font color override',
      description: 'Overrides the stylesheet text color for this control.',
      format: 'HEX (#RRGGBB / #RRGGBBAA), color name, or {x:Static ...}.',
    },
    ru: {
      title: 'Переопределение цвета текста',
      description: 'Задаёт собственный цвет текста поверх текущей таблицы стилей.',
      format: 'HEX (#RRGGBB / #RRGGBBAA), имя цвета или {x:Static ...}.',
    },
    examples: ['#E0E0E0', '#FFD700'],
  },
  Disabled: {
    en: {
      title: 'Disabled',
      description: 'Disables interaction for buttons, checkboxes, or sliders.',
      format: 'True or False.',
    },
    ru: {
      title: 'Отключён',
      description: 'Делает кнопку, чекбокс или слайдер неактивным (не реагирует на нажатия).',
      format: 'True или False.',
    },
    examples: ['True', 'False'],
  },
  Pressed: {
    en: {
      title: 'Pressed / checked state',
      description: 'For CheckBox: checked state. For ToggleMode buttons: whether it starts pressed.',
      format: 'True or False.',
    },
    ru: {
      title: 'Нажатое / отмеченное состояние',
      description: 'Для CheckBox — стоит ли галочка; для кнопки с ToggleMode — зажата ли она.',
      format: 'True или False.',
    },
    examples: ['True', 'False'],
  },
  ToggleMode: {
    en: {
      title: 'Toggle mode',
      description: 'When True, clicking toggles the button between pressed and unpressed states.',
      format: 'True or False.',
    },
    ru: {
      title: 'Режим переключателя',
      description: 'Если True, кнопка фиксируется в нажатом состоянии при клике (как тумблер).',
      format: 'True или False.',
    },
    examples: ['True', 'False'],
  },
  MuteSounds: {
    en: {
      title: 'Mute click sound',
      description: 'Disables the default UI button press sound.',
      format: 'True or False.',
    },
    ru: {
      title: 'Без звука клика',
      description: 'Отключает стандартный UI-звук нажатия кнопки.',
      format: 'True или False.',
    },
  },

  // === Textures, Progress & Lines ===
  TexturePath: {
    en: {
      title: 'Texture path',
      description: 'Virtual path to a .png/.svg or .rsi resource relative to Resources/.',
      format: 'Path starting with /Textures/...',
    },
    ru: {
      title: 'Путь к текстуре',
      description: 'Виртуальный путь к .png/.svg или .rsi относительно папки Resources/.',
      format: 'Путь, начинающийся с /Textures/...',
    },
    examples: ['/Textures/Interface/Nano/button.svg.96dpi.png'],
  },
  TextureNormal: {
    en: {
      title: 'Normal state texture',
      description: 'Image path used for TextureButton in its normal state.',
      format: 'Path starting with /Textures/...',
    },
    ru: {
      title: 'Текстура (обычное состояние)',
      description: 'Путь к изображению для TextureButton в обычном состоянии.',
      format: 'Путь вида /Textures/...',
    },
  },
  TextureScale: {
    en: {
      title: 'Texture scale',
      description: 'Multiplier for the source texture dimensions along X and Y.',
      format: 'X Y — two numbers separated by space (1 1 = original, 2 2 = 2x larger).',
    },
    ru: {
      title: 'Масштаб текстуры',
      description: 'Множитель размера исходной текстуры по осям X и Y.',
      format: 'X Y — два числа через пробел (1 1 = оригинал, 2 2 = в 2 раза крупнее).',
    },
    examples: ['1 1', '2 2', '4 4'],
  },
  Stretch: {
    en: {
      title: 'Texture stretch mode',
      description:
        'Keep: original size; Scale: fill entire rect; KeepAspectCentered: fit keeping aspect ratio centered; Tile: repeat pattern.',
      format: 'TextureRect.StretchMode value.',
    },
    ru: {
      title: 'Режим растяжения текстуры',
      description:
        'Keep — исходный размер; Scale — растянуть на всю область; KeepAspectCentered — вписать с сохранением пропорций по центру; Tile — замостить плиткой.',
      format: 'Значение TextureRect.StretchMode.',
    },
    examples: ['KeepAspectCentered', 'Scale', 'Tile'],
  },
  MinValue: {
    en: {
      title: 'Minimum value',
      description: 'Lower bound for ProgressBar or Slider.',
      format: 'Number (float).',
    },
    ru: {
      title: 'Минимальное значение',
      description: 'Нижняя граница диапазона для ProgressBar или Slider.',
      format: 'Число (float).',
    },
    examples: ['0'],
  },
  MaxValue: {
    en: {
      title: 'Maximum value',
      description: 'Upper bound for ProgressBar or Slider.',
      format: 'Number (float).',
    },
    ru: {
      title: 'Максимальное значение',
      description: 'Верхняя граница диапазона для ProgressBar или Slider.',
      format: 'Число (float).',
    },
    examples: ['100', '1'],
  },
  Value: {
    en: {
      title: 'Current value',
      description: 'Fill level of ProgressBar or thumb position of Slider (between MinValue and MaxValue).',
      format: 'Number (float).',
    },
    ru: {
      title: 'Текущее значение',
      description: 'Заполненность ProgressBar или положение ползунка Slider (от MinValue до MaxValue).',
      format: 'Число (float).',
    },
    examples: ['50', '0.5'],
  },
  Color: {
    en: {
      title: 'Color',
      description: 'Line color (HLine/VLine) or element color.',
      format: 'HEX (#RRGGBB / #RRGGBBAA), color name, or {x:Static ...}.',
    },
    ru: {
      title: 'Цвет',
      description: 'Цвет линии (HLine/VLine) или элемента.',
      format: 'HEX (#RRGGBB / #RRGGBBAA), имя цвета или {x:Static ...}.',
    },
    examples: ['#484F66', '#FFFFFF'],
  },
  Thickness: {
    en: {
      title: 'Thickness',
      description: 'Line thickness in pixels (HLine / VLine).',
      format: 'Number in pixels.',
    },
    ru: {
      title: 'Толщина',
      description: 'Толщина линии в пикселях (для HLine / VLine).',
      format: 'Число в пикселях.',
    },
    examples: ['1', '2'],
  },
  Spacing: {
    en: {
      title: 'Spacer size',
      description: 'Width of HSpacer or height of VSpacer in pixels.',
      format: 'Number in pixels.',
    },
    ru: {
      title: 'Размер распорки',
      description: 'Ширина HSpacer или высота VSpacer в пикселях.',
      format: 'Число в пикселях.',
    },
    examples: ['8', '16'],
  },
  BackgroundColor: {
    en: {
      title: 'Background color (StyleBoxFlat)',
      description: 'Fill color of a StyleBoxFlat rectangle.',
      format: 'HEX (#RRGGBB / #RRGGBBAA) or {x:Static ...}.',
    },
    ru: {
      title: 'Цвет фона (StyleBoxFlat)',
      description: 'Заливка прямоугольника StyleBoxFlat.',
      format: 'HEX (#RRGGBB / #RRGGBBAA) или {x:Static ...}.',
    },
    examples: ['#1E1E24', '#141418CC'],
  },
  BorderColor: {
    en: {
      title: 'Border color (StyleBoxFlat)',
      description: 'Outline color of StyleBoxFlat.',
      format: 'HEX (#RRGGBB / #RRGGBBAA) or {x:Static ...}.',
    },
    ru: {
      title: 'Цвет рамки (StyleBoxFlat)',
      description: 'Цвет контура вокруг StyleBoxFlat.',
      format: 'HEX (#RRGGBB / #RRGGBBAA) или {x:Static ...}.',
    },
    examples: ['#4A4F63'],
  },
  BorderThickness: {
    en: {
      title: 'Border thickness (StyleBoxFlat)',
      description: 'Border width on each side of StyleBoxFlat in pixels.',
      format: 'L T R B (1, 2, or 4 numbers separated by spaces).',
    },
    ru: {
      title: 'Толщина рамки (StyleBoxFlat)',
      description: 'Толщина обводки с каждой стороны StyleBoxFlat в пикселях.',
      format: 'L T R B (1, 2 или 4 числа через пробел).',
    },
    examples: ['1', '2', '0 0 0 2'],
  },
};

function describeValueKind(
  prop: ControlProperty,
  catalog: ResolvedCatalog | null,
  locale: Locale
): { format: string; examples?: string[]; enumValues?: string[] } {
  const isRu = locale === 'ru';

  switch (prop.valueKind) {
    case 'bool':
      return {
        format: isRu
          ? 'Логическое значение: True (включено) или False (выключено).'
          : 'Boolean value: True (enabled) or False (disabled).',
        examples: ['True', 'False'],
      };
    case 'number':
      return {
        format: isRu
          ? `Число (${prop.typeName}). Дробную часть пиши через точку.`
          : `Numeric value (${prop.typeName}). Use a dot for decimals.`,
        examples: ['0', '10'],
      };
    case 'vector2':
      return {
        format: isRu
          ? 'Два числа через пробел: X Y (или W H — Ширина Высота в пикселях).'
          : 'Two numbers separated by space: X Y (or W H — Width Height in pixels).',
        examples: ['100 40', '1 1'],
      };
    case 'thickness':
      return {
        format: isRu
          ? 'Отступы L T R B (Лево Верх Право Низ в px): 1 число — все стороны; 2 числа — Горизонталь Вертикаль; 4 числа — по отдельности.'
          : 'Edges L T R B (Left Top Right Bottom in px): 1 number = all sides; 2 numbers = Horizontal Vertical; 4 numbers = individual edges.',
        examples: ['8', '8 4', '0 4 0 8'],
      };
    case 'color':
      return {
        format: isRu
          ? 'Цвет в формате #RRGGBB, #RRGGBBAA, имя цвета (White, Red) или {x:Static ...}.'
          : 'Color as #RRGGBB, #RRGGBBAA, named color (White, Red), or {x:Static ...}.',
        examples: ['#FFFFFF', '#2B2F3DFF'],
      };
    case 'enum': {
      const vals = prop.enumKey && catalog ? (catalog.raw.enums[prop.enumKey] ?? []) : [];
      return {
        format: isRu
          ? vals.length > 0
            ? `Перечисление (${prop.typeName}). Выберите одно из допустимых значений.`
            : `Перечисление (${prop.typeName}).`
          : vals.length > 0
            ? `Enum (${prop.typeName}). Select one of the allowed values.`
            : `Enum (${prop.typeName}).`,
        enumValues: vals.length > 0 ? vals : undefined,
      };
    }
    case 'string':
      return {
        format: isRu
          ? "Строка текста или ключ локализации {Loc 'ключ'}."
          : "Plain text string or localization key {Loc 'key'}.",
      };
    default:
      return {
        format: isRu
          ? `Объектное свойство (${prop.typeName}). Обычно задаётся через вложенный тег <Control.${prop.name}> или из .xaml.cs.`
          : `Object property (${prop.typeName}). Usually configured via nested element <Control.${prop.name}> or in .xaml.cs.`,
      };
  }
}

export function getPropertyDoc(
  prop: ControlProperty,
  attrKey: string,
  catalog: ResolvedCatalog | null,
  locale: Locale
): PropertyDoc {
  const known = KNOWN_DOCS[attrKey] ?? KNOWN_DOCS[prop.name];
  const fallback = describeValueKind(prop, catalog, locale);

  if (known) {
    const loc = known[locale];
    return {
      title: loc.title,
      description: loc.description,
      format: loc.format ?? fallback.format,
      examples: known.examples ?? fallback.examples,
      enumValues: fallback.enumValues,
    };
  }

  const isRu = locale === 'ru';
  const ownerNote =
    prop.isAttached && prop.ownerType
      ? isRu
        ? `Attached-свойство родительского контейнера ${prop.ownerType}.`
        : `Attached property provided by parent container ${prop.ownerType}.`
      : isRu
        ? `Свойство контрола типа ${prop.typeName}.`
        : `Control property of type ${prop.typeName}.`;

  return {
    title: prop.name,
    description: ownerNote,
    format: fallback.format,
    examples: fallback.examples,
    enumValues: fallback.enumValues,
  };
}

export function getCustomAttrDoc(attrName: string, locale: Locale): PropertyDoc {
  const known = KNOWN_DOCS[attrName];
  if (known) {
    const loc = known[locale];
    return {
      title: loc.title,
      description: loc.description,
      format: loc.format,
      examples: known.examples,
    };
  }

  const isRu = locale === 'ru';
  return {
    title: attrName,
    description: isRu
      ? 'Пользовательский или нестандартный XAML-атрибут, не найденный среди обычных свойств этого контрола.'
      : 'Custom or non-standard XAML attribute not found in this control property list.',
    format: isRu
      ? 'Текстовое значение атрибута или разметка {Loc ...} / {x:Static ...}.'
      : 'Attribute text value or markup extension {Loc ...} / {x:Static ...}.',
  };
}
