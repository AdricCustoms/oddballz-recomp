#!/bin/bash
# regenerate, build and run the recompiled game with tracing.
#   NOBUILD=1  skip straight to running        DRAG=1  drag an egg into the playpen (synthetic mouse!)
#   RUNSECS=n  how long to let it run          DRAGWAIT=n  seconds before the drag starts
cd "$(dirname "$0")"
if [ -z "$NOBUILD" ]; then
  python -I recomp.py game/ODDBALLZ.WAD out_game seeds_game.txt | grep -v missing: | tail -8
  dotnet build Recomp.csproj -p:Gen=out_game -nologo -v q 2>&1 | grep -E " error |rror\(s\)" | sed 's/\[C:.*//' | sort -u | head -20
fi
export RECOMP_TRACE=1
export ODDBALLZ_DIR="$(cygpath -w "$PWD/game")"
export RECOMP_NOUI=${RECOMP_NOUI-1} RECOMP_NOSOUND=${RECOMP_NOSOUND-1}
if [ -n "$DRAG" ]; then
  (timeout ${RUNSECS:-55} ./bin/out_game/recomp_out_game.exe "$@" > run.log 2>&1; echo "exit=$?" >> run.log) &
  powershell -NoProfile -ExecutionPolicy Bypass -File test_drag.ps1 ${DRAGWAIT:-26} drag
  wait
  tail -1 run.log
else
  timeout ${RUNSECS:-30} ./bin/out_game/recomp_out_game.exe "$@" > run.log 2>&1
  echo "exit=$?"
fi
grep -v "^FAULT\|^   at \|^---\|^exit=" run.log | tail -${TAILN:-25}
grep -A12 "^RECOMP FAULT" run.log | grep "^   at" | cut -c1-110 | head -12
