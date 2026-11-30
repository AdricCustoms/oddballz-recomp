#!/bin/bash
# asmfn.sh <Seg file number> <function name>  -> prints the function's original assembly, compactly
f=out_game/Seg$1.cs
awk -v fn="public static void $2(" 'index($0, fn) {on=1; next} on && /public static void/ {exit} on {print}' "$f" \
 | awk -F' // ' '{ lab=""; if (match($1,/L_[0-9A-F]+:/)) lab=substr($1,RSTART+2,4); printf "%-5s%s\n", lab, $NF }' \
 | grep -v "^ *$\|^     {\|^     }\|L_nl" \
 | sed 's/dword ptr /d:/g; s/word ptr //g; s/byte ptr /b:/g; s/ss:\[bp+0xFF\([0-9A-F][0-9A-F]\)\]/v\1/g; s/ss:\[bp+0x\([0-9A-F]*\)\]/arg\1/g'
