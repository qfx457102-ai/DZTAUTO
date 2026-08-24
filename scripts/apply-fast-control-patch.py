#!/usr/bin/env python3
from pathlib import Path
import shutil, sys

root = Path(__file__).resolve().parents[1]
wda = Path(sys.argv[1]) if len(sys.argv) > 1 else root / 'vendor' / 'WebDriverAgent'
src = root / 'WDAFastControl' / 'FBFastControlServer.m'
if not src.exists():
    raise SystemExit(f'missing {src}')
# Compile the extension in the same translation unit as an existing WDA source file. This deliberately
# avoids editing project.pbxproj, which makes the patch far less sensitive to upstream Xcode project churn.
target = wda / 'WebDriverAgentLib' / 'Routing' / 'FBWebServer.m'
if not target.exists():
    candidates = list((wda / 'WebDriverAgentLib').rglob('FBWebServer.m'))
    if not candidates:
        raise SystemExit('FBWebServer.m not found; upstream layout changed')
    target = candidates[0]
install_dir = target.parent / 'FastControl'
install_dir.mkdir(parents=True, exist_ok=True)
shutil.copy2(src, install_dir / src.name)
marker = '// WDA-VIDEO-PRODUCTION FASTCONTROL V6'
text = target.read_text(encoding='utf-8')
if marker not in text:
    text += f'\n\n{marker}\n#import "FastControl/FBFastControlServer.m"\n'
    target.write_text(text, encoding='utf-8')
print(f'FastControl v6 patched into {target}')
