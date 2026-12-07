# SS14 XAML Editor

[English](#english) | [Русский](#русский)

---

<a id="english"></a>

# SS14 XAML Editor

A standalone visual and code editor for [Space Station 14](https://github.com/space-wizards/space-station-14) / RobustToolbox XAML UI files.
Works with **any SS14 fork** — just point it at your project folder.

> [!WARNING]
> Work in progress!
> The tool is still in active development. Expect bugs and missing features. Make backups before editing important UI files.

> [!NOTE]
> Vibecoding!
> This project was created using generative AI technologies. If you don't like it, don't use it.

<!-- TODO: Replace with a screenshot of SS14 XAML Editor -->
<img width="1919" height="747" alt="image" src="https://github.com/user-attachments/assets/f5e92e61-f329-4c3c-aba2-64ea7705eac7" />

---

## What it does

- Edit `.xaml` files in **Code**, **Split**, or **Design** mode with live layout preview and XAML tree navigation
- Auto-completes controls, properties, attached properties, and events from your project's C# codebase via Roslyn
- Validates XAML syntax and references, and provides an Inspector with format hints (`L T R B`, `W H`) and bilingual (`EN` / `RU`) docs
- Previews controls in **Game View** with `.ftl` localization resolution, stylesheet rules, fonts, and textures/RSI sprites
- Inspects paired `.xaml.cs` files, previews diffs, and safely generates or patches event subscriptions and handlers

---

## Quick start

### Option A — Launch scripts (recommended)

Clone the repository and run the launcher for your platform:

```bash
git clone https://github.com/<your-username>/<your-repo>
cd <your-repo>
```

* **Windows:** Double-click `start.bat` (or run `start.bat` from Command Prompt / PowerShell)
* **Linux / macOS:**

```bash
chmod +x start.sh
./start.sh
```

On first run, the launcher installs frontend dependencies if needed, starts both the ASP.NET Core backend and Vite dev server, waits for the web UI, and opens `http://localhost:5173` in your browser.

### Option B — Run backend and frontend manually

Requires [.NET SDK](https://dotnet.microsoft.com/download) and Node.js / npm:

```bash
# 1. Start the ASP.NET Core backend
cd backend
dotnet run

# 2. In a second terminal, start the Vite frontend
cd frontend
npm install
npm run dev
```

Open `http://localhost:5173` in your browser and select your SS14 repository root folder.

---

## Architecture & how it works

The project is split into an ASP.NET Core backend and a React + Vite frontend.

Highlights:

- **Roslyn-powered analysis.** Scans C# code in the workspace to build the control catalog, inspect `.xaml.cs` files, and apply safe code-behind patches without breaking existing code.
- **Game View preview.** Resolves `{Loc '...'}` keys from `.ftl` locale files, loads fonts and textures/RSI metadata from `Resources/`, and approximates layout/style rules on a CSS Grid canvas.
- **File tree with undo/redo.** Supports browsing, filtering XAML/code-behind files, creating new `.xaml` files, clipboard operations, and history undo/redo.
- **Cross-platform startup.** `start.bat` and `start.sh` coordinate dependency installation, backend/frontend processes, and clean shutdown.

---

## Notes & limitations

- Style, font, and localization previews are based on static analysis and CSS approximation — always verify complex custom controls and runtime behavior in-game.
- Review `.xaml.cs` diffs in the Code-Behind modal before applying changes to your fork.

## License

This project is licensed under the [MIT License](LICENSE).

---

<a id="русский"></a>

# SS14 XAML Editor

Автономный визуальный и кодовый редактор XAML-интерфейсов для [Space Station 14](https://github.com/space-wizards/space-station-14) и RobustToolbox.
Работает с **любым форком SS14** — достаточно указать папку вашего проекта.

> [!WARNING]
> В активной разработке!
> Инструмент продолжает развиваться, возможны баги и нехватка отдельных функций. Делайте резервные копии перед масштабным редактированием важных UI-файлов.

> [!NOTE]
> Вайбкодинг!
> Весь этот проект создан с использованием генеративных ИИ-технологий. Если вам такое не нравится — просто не пользуйтесь им.

<!-- TODO: Замени на скриншот SS14 XAML Editor -->
<img width="1919" height="747" alt="image" src="https://github.com/user-attachments/assets/f5e92e61-f329-4c3c-aba2-64ea7705eac7" />

---

## Что умеет

- Редактирование `.xaml` в режимах **Code**, **Split** и **Design** с живым предпросмотром раскладки и навигацией по дереву XAML
- Автодополнение контролов, свойств, attached-свойств и событий из C#-кода проекта через Roslyn
- Проверка синтаксиса и ссылок XAML, а также Инспектор с подсказками форматов (`L T R B`, `W H`) и справкой на двух языках (`EN` / `RU`)
- **Игровой вид** с подстановкой локализации из `.ftl`, правил стилей, шрифтов и текстур / RSI-спрайтов
- Анализ парных `.xaml.cs`, просмотр diff и безопасная генерация или патч подписок и обработчиков событий

---

## Быстрый старт

### Вариант А — Скрипты запуска (рекомендуемый)

Клонируйте репозиторий и запустите скрипт для вашей ОС:

```bash
git clone https://github.com/<your-username>/<your-repo>
cd <your-repo>
```

* **Windows:** Запустите `start.bat` двойным кликом (или из командной строки / PowerShell)
* **Linux / macOS:**

```bash
chmod +x start.sh
./start.sh
```

При первом запуске скрипт при необходимости установит зависимости фронтенда, запустит бэкенд на ASP.NET Core и dev-сервер Vite, дождётся готовности веб-интерфейса и откроет `http://localhost:5173` в браузере.

### Вариант Б — Ручной запуск бэкенда и фронтенда

Потребуются [.NET SDK](https://dotnet.microsoft.com/download) и Node.js / npm:

```bash
# 1. Запустить бэкенд на ASP.NET Core
cd backend
dotnet run

# 2. Во втором терминале запустить фронтенд на Vite
cd frontend
npm install
npm run dev
```

Откройте `http://localhost:5173` в браузере и выберите корневую папку репозитория SS14.

---

## Архитектура и как это устроено

Проект разделён на бэкенд на ASP.NET Core и фронтенд на React + Vite.

Ключевые особенности:

- **Анализ через Roslyn.** Сканирует C#-код в рабочей области для построения каталога контролов, проверки `.xaml.cs` и аккуратного добавления подписок и обработчиков без порчи существующего кода.
- **Игровой предпросмотр.** Подставляет ключи `{Loc '...'}` из `.ftl`-файлов, подгружает шрифты и текстуры / метаданные RSI из `Resources/` и аппроксимирует раскладку и стили на холсте с CSS Grid.
- **Дерево файлов с отменой/повтором.** Поддерживает навигацию, фильтр XAML и code-behind файлов, создание новых `.xaml`, операции буфера обмена и undo/redo истории дерева.
- **Кроссплатформенный запуск.** `start.bat` и `start.sh` берут на себя установку зависимостей, запуск процессов бэкенда/фронтенда и их остановку.

---

## Примечания и ограничения

- Предпросмотр стилей, шрифтов и локализации строится на статическом анализе и CSS-аппроксимации — сложные кастомные контролы и поведение в рантайме всегда проверяйте в самой игре.
- Перед применением изменений в форк проверяйте diff в окне генератора Code-Behind (`.xaml.cs`).

## Лицензия

Проект распространяется по лицензии [MIT License](LICENSE).
