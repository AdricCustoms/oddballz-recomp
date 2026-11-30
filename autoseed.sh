#!/bin/bash
# Run the game repeatedly; each time it stops on a function or label the recompiler has not seen,
# add it to seeds_game.txt and rebuild. Stops at the first fault of any other kind.
cd "$(dirname "$0")"
for i in $(seq 1 ${ROUNDS:-8}); do
  TAILN=1 bash run_game.sh > auto.log 2>&1
  fault=$(grep -m1 "^RECOMP FAULT" run.log)
  seed=$(echo "$fault" | sed -n 's/.*(seed seg \([0-9]*\) off \([0-9A-F]*\)).*/\1 \2/p')
  lab=$(echo "$fault" | sed -n 's/.*(label seed: \(L [0-9]* [0-9A-F]*\)).*/\1/p')
  if [ -n "$seed" ] && [ "${seed%% *}" -lt 60 ]; then echo "$seed" >> seeds_game.txt; echo "round $i: + function $seed"
  elif [ -n "$lab" ]; then echo "$lab" >> seeds_game.txt; echo "round $i: + label $lab"
  else break; fi
done
grep -E "^functions|Error\(s\)|exit=" auto.log
grep -v "^FAULT\|^   at \|^---" run.log | tail -${TAILN:-12}
grep -A12 "^RECOMP FAULT" run.log | grep "^   at" | cut -c1-110 | head -8
