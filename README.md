# TyperHyper

A lightweight native Windows desktop & system-tray application that captures the entire screen, sends it to an OpenRouter vision model, reports live loading progress in the clipboard, and automatically pastes the processed answer whenever you type `/go` in any text field.

## Features
- **Full-Screen Capture**: Captures the entire virtual screen (all monitors or primary screen) using a global hotkey (default: `Ctrl+Shift+S`) or the **Capture & Process** button.
- **OpenRouter Vision Streaming**: Sends the screenshot to any OpenRouter vision-capable model (default: `nvidia/nemotron-3.5-super-vl:free`, with live **Refresh Vision Models** discovery and automatic Tesseract OCR fallback for text-only chat models).
- **Smart Clipboard Status**:
  - While processing: clipboard updates to `still loading <percentage>%` (e.g. `still loading 45%`), so pressing `Ctrl+V` shows live loading status.
  - On completion (`100%`): clipboard updates to `100 completed answer ready`.
- **`/go` Global Human-Speed Auto-Typer**: Type `/go` into any active text field (IDE, browser, coding platform, Notepad, etc.) to automatically erase `/go` and type the processed answer at human speed natively inside `TyperHyper.exe` (no external helper `.exe` needed). Supports:
  - **Human Typer (Default)**: Native `SendInput` Unicode + Enter/Tab pacing with configurable `ms/char` delay (`12 ms` default), natural jitter, and instant **Esc** abort.
  - **Instant Paste (`Ctrl+V`)**: Immediate clipboard paste.
- **System Tray Background Mode**: Closing the window minimizes it to the system tray so hotkeys and `/go` remain active.

## Install, Build & Run
Run the single-file Setup Wizard [TyperHyperSetup.exe](TyperHyperSetup.exe) to install TyperHyper with Desktop/Start Menu shortcuts, optional Windows startup, online OpenRouter API verification, and Windows Apps & Features uninstall support—or run [TyperHyper.exe](TyperHyper.exe) / [dist/TyperHyper.exe](dist/TyperHyper.exe) directly.

To rebuild both `dist\TyperHyper.exe` and `TyperHyperSetup.exe` from source:

```bat
build.bat
```

## Configuration
- Open the **OpenRouter & Trigger Settings** tab in TyperHyper and paste your OpenRouter API key (`sk-or-...`), or set the `OPENROUTER_API_KEY` environment variable before launching.
- Settings are stored in `%AppData%\TyperHyper\config.json`.
