#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""build.py — сборка ServicePulse.exe встроенным в Windows компилятором C# (csc.exe).

Требования: только Windows (.NET Framework 4.x, входит в состав Windows 10/11) и Python 3.8+.
Запуск:      python build.py
Результат:   ServicePulse.exe в корне проекта (~1,9 МБ): код приложения + встроенный
             сжатый рантайм zapret (winws2.exe, Lua-скрипты и списки Flowseal).
"""

from __future__ import annotations

import gzip
import os
import shutil
import subprocess
import sys
import tempfile
import zipfile
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parent
APP_NAME = "ServicePulse.exe"
RUNTIME_DIR = ROOT / "zapret-runtime"
RUNTIME_RESOURCE = "zapret-runtime.zip.gz"

SOURCES = [
    "src/Json.cs",
    "src/Config.cs",
    "src/Checker.cs",
    "src/Program.cs",
    "src/Layered.cs",
    "src/MainForm.cs",
    "src/MainFormPaint.cs",
    "src/MainFormIcons.cs",
    "src/AddServiceDialog.cs",
    "src/MiniPanel.cs",
    "src/VpnProbe.cs",
    "src/VpnControl.cs",
    "src/Zapret.cs",
    "src/ZapretStrategies.cs",
    "src/UpdateCheck.cs",
    "src/BuildInfo.cs",
]

REFERENCES = ["System.dll", "System.Core.dll", "System.Drawing.dll", "System.Windows.Forms.dll",
              "System.Management.dll", "System.IO.Compression.dll", "System.ServiceProcess.dll",
              "System.Security.dll"]


def find_csc() -> Path:
    """Ищет компилятор C# в .NET Framework 4.x (64-битный, затем 32-битный)."""
    windir = Path(shutil.which("cmd") or r"C:\Windows\System32\cmd.exe").parent
    candidates = [
        windir / "Microsoft.NET" / "Framework64" / "v4.0.30319" / "csc.exe",
        windir / "Microsoft.NET" / "Framework" / "v4.0.30319" / "csc.exe",
    ]
    # shutil.which("cmd") может вернуть System32, а на 32-битном Python — SysWOW64.
    candidates.append(Path(r"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"))
    candidates.append(Path(r"C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"))
    for path in candidates:
        if path.exists():
            return path
    raise FileNotFoundError("Не найден csc.exe (.NET Framework 4.x)")


def find_references(csc: Path) -> list[str]:
    """Ссылки на сборки: базовые + UI Automation (нужны для кнопки клиента AmneziaVPN)."""
    refs = [Path(r) for r in REFERENCES]
    wpf = csc.parent / "WPF"
    for name in ("UIAutomationClient.dll", "UIAutomationTypes.dll"):
        path = wpf / name
        if not path.exists():
            raise FileNotFoundError(f"Не найдена сборка UI Automation: {path}")
        refs.append(path)
    return [str(r) for r in refs]


def pack_runtime(dest: Path) -> None:
    """Упаковывает zapret-runtime в gzip(zip) для встраивания в exe ресурсом."""
    if not RUNTIME_DIR.is_dir():
        raise FileNotFoundError("Не найдена папка zapret-runtime")
    raw_zip = dest.with_suffix(".zip")
    with zipfile.ZipFile(raw_zip, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for dirpath, dirnames, filenames in os.walk(RUNTIME_DIR):
            dirnames.sort()
            for filename in sorted(filenames):
                full = Path(dirpath) / filename
                rel = full.relative_to(RUNTIME_DIR).as_posix()
                zf.write(full, rel)
    with open(raw_zip, "rb") as src, open(dest, "wb") as raw_dst:
        with gzip.GzipFile(filename="", mode="wb", fileobj=raw_dst, compresslevel=9, mtime=0) as gz:
            shutil.copyfileobj(src, gz, 1024 * 1024)


def git(*args: str) -> str:
    """Git-команда в корне проекта; при любой ошибке — пустая строка."""
    try:
        r = subprocess.run(["git", "-C", str(ROOT), *args],
                           capture_output=True, text=True, timeout=15)
        return r.stdout.strip() if r.returncode == 0 else ""
    except Exception:
        return ""


def write_build_info() -> None:
    """Генерирует src/BuildInfo.cs: commit и версия (git describe) сборки.
    Используется проверкой обновлений — сравнивает свой commit с HEAD репозитория."""
    commit = git("rev-parse", "--short", "HEAD") or "unknown"
    git("fetch", "--tags", "--quiet")  # теги для версии; без сети просто пропустится
    version = git("describe", "--tags", "--always") or commit
    build_time = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    src = ROOT / "src" / "BuildInfo.cs"
    src.write_text(
        "namespace ServiceChecker\n"
        "{\n"
        "    // Сгенерировано build.py — не редактировать вручную.\n"
        "    static class BuildInfo\n"
        "    {\n"
        f'        public const string Commit = "{commit}";\n'
        f'        public const string Version = "{version}";\n'
        f'        public const string BuildTime = "{build_time}";\n'
        "    }\n"
        "}\n",
        encoding="utf-8")


def main() -> int:
    write_build_info()
    missing = [s for s in SOURCES if not (ROOT / s).exists()]
    if missing:
        print("Не найдены исходники:", ", ".join(missing))
        return 1
    if not (ROOT / "services.template.json").exists():
        print("Не найден services.template.json")
        return 1
    if not (RUNTIME_DIR / "bin" / "winws2.exe").exists():
        print("Не найден рантайм zapret (zapret-runtime/bin/winws2.exe)")
        return 1

    csc = find_csc()
    # Необязательный аргумент — путь к выходному exe (удобно, когда корневой
    # ServicePulse.exe занят запущенным приложением): python build.py dist/x.exe
    out = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else ROOT / APP_NAME

    with tempfile.TemporaryDirectory(prefix="sc-build-") as tmp:
        runtime_gz = Path(tmp) / RUNTIME_RESOURCE
        pack_runtime(runtime_gz)
        print(f"Рантайм zapret: {runtime_gz.stat().st_size:,} байт (сжатый)".replace(",", " "))

        cmd = [
            str(csc),
            "-nologo",
            "-target:winexe",
            "-optimize+",
            f"-out:{out}",
            *[f"-r:{r}" for r in find_references(csc)],
            "-win32manifest:src/app.manifest",
            "-resource:services.template.json,services.json",
            f"-resource:{runtime_gz},{RUNTIME_RESOURCE}",
        ]
        if (ROOT / "app.ico").exists():
            cmd.append("-win32icon:app.ico")
        else:
            print("app.ico не найден — собираю без иконки")
        if (ROOT / "logo.png").exists():
            cmd.append("-resource:logo.png,app-logo.png")
        cmd.extend(str(ROOT / s) for s in SOURCES)

        print("Сборка:", " ".join(cmd))
        result = subprocess.run(cmd, cwd=ROOT)
        if result.returncode != 0:
            print(f"Ошибка компиляции (код {result.returncode})")
            return result.returncode

    # Старое имя exe (до переименования в ServicePulse) больше не нужно.
    legacy = ROOT / "ServiceChecker.exe"
    if legacy.exists() and legacy != out:
        try:
            legacy.unlink()
            print("Удалён устаревший ServiceChecker.exe")
        except OSError as e:
            print("Не удалось удалить ServiceChecker.exe:", e)

    size = out.stat().st_size
    print(f"Готово: {out}  ({size:,} байт, {size / 1024:.1f} КБ)".replace(",", " "))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
