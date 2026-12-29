"""Rende visibili a ctranslate2/faster-whisper le DLL cuBLAS e cuDNN installate nel venv."""
import os
import sys
from pathlib import Path


def setup_cuda_dlls():
    base = Path(sys.prefix) / "Lib" / "site-packages" / "nvidia"
    if not base.is_dir():
        return
    for sub in base.iterdir():
        for name in ("bin", "lib"):
            d = sub / name
            if d.is_dir():
                os.add_dll_directory(str(d))
                os.environ["PATH"] = str(d) + os.pathsep + os.environ.get("PATH", "")
