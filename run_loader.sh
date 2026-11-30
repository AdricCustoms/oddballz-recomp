#!/bin/bash
# regenerate, build and run the recompiled loader with tracing
cd "$(dirname "$0")"
python -I recomp.py ../ODDBALLZ.EXO/ODDBALLZ.EXE out_loader seeds_loader.txt | tail -6
dotnet build Recomp.csproj -p:Gen=out_loader -nologo -v q 2>&1 | grep -E " error |rror\(s\)" | sort -u | head -20
export RECOMP_TRACE=1 RECOMP_NOUI=1 ODDBALLZ_DIR="$(cygpath -w "$PWD/../ODDBALLZ.EXO")"
timeout 30 ./bin/out_loader/recomp_out_loader.exe "$@" 2>&1 | grep -v "^FAULT\|^   at Recomp.Cpu\|Host.Main" | tail -${TAILN:-25}
