# Oddballz behaviours: how they work, and how to move tricks between breeds
(research notes, 2026-11-16)

## The chain
1. **Event** (situation). The brain (segment 29) raises numbered event messages, 0-197.
   Known: 17 = over-tickled while petting, 18 = shaken while held (cursor wiggling), 40/41 = just hatched,
   169 and 172 = idle noticing; 34, 37, 43, 108 seen in normal play.
2. **Decision table** (breed `RDB` in .ODX = `SDB` in .ODD, text "DTB Section 1"). One row per event:
   `event  chance%  r1 w1 x1  r2 w2 x2  r3 w3 x3`: up to three reactions with weights (-1 = nothing).
   A hatched pet keeps its own copy in `CODE.RMB` ("MTB Section 1", 198 rows by position); rewards and
   discipline change the weights there (training). Code: segment 37 (F37_1138 decides, F37_1615/19E5 learn).
3. **Reaction -> action**. Reactions 91-301 go through a switch in F35_2B2A (jump table seg 35 @0x362B;
   full list in `reactions.txt`). 91 -> 716 (explode); 250 -> 962; **282-301 -> actions 984-1003**.
4. **Action** = entry in the breed's behaviour script (`SCP`): 1043 numbered actions, same slots in every
   breed. Read/write with `scp.py` (round-trips byte for byte).

## Script format
`(c) ... Lets not talk about me.\0`, u16 176, u16 82, u16 0, u16 nActions (1043), then nActions x 16 bytes:
`scriptCount, fromPose, toPose, 'C'/'D', ?, loopFlag, u32 codeOffset`, then u32 codeWords and the code.
Each script = `[length incl. itself] 30000 ... 30064`. Opcodes are 30000 + n, named in the game's own table
(data segment 0x13FE, 44 bytes each); `scpcode.py` has the full list with argument types:
- playAction (a#), playLayeredAction (a##), sequence (frames a..b), soundPlay 1-5 (sound list indices),
  setFudgerRate/Target/Now (dial, value), resetFudger, startLoop/endLoop, rand (any argument may be `30028 a b`),
  lookAtUser/lookAtSprite, alignFudgeBallToPtSetup, glueScripts...
- Dials ("fudgers") 0-39 are body dials shared by all breeds (0 = head aim). **Dial 40+g shows prop group g**.
- Animation frames are a shared library: the same frame numbers mean the same motion in every breed.

## What is breed-specific
Comparing breeds: actions **962-982 and 984-1003** differ in every breed (the breed block), plus a few others
(153, 400, 409, 455, 463, 550, 570, 704, 732, 886, 916-922, 940, 1014, 1022, 1033, 1035, 1042). Snowbo differs
in ~190 actions (a heavily custom breed). The explosion (716) is the same in every breed; the Honker explodes
because its table leans on reaction 91.
Zott's "antennae" are its tail (balls 43-48 projected over the head by [Project Ball]); the Honker omits them.

## Moving tricks: transplant.py (working prototype)
`python -I transplant.py <target folder> <donor folder> "<new name>" <work folder>`, then apply the manifest
with the launcher (`ODDLAUNCHER_APPLY=<work>\manifest.txt`; uses NeWriter.Replace and the new NeWriter.Add).
It copies the donor's breed block (plus any differing action it calls), re-points sounds by file name
(adding missing WAVs), swaps the costume props (groups 15+, bands, textures; group numbers kept so the
dials match), re-pins props whose body ball the target leaves out (ears -> head, tail -> butt), and takes
the donor's decision rows for events that lead to breed reactions (250, 282-301).
Verified in the dev game: a Honker with Zott's tricks hatches with a normal body and performs Zott's reaction
295 (actions 997 -> 985/996 -> 265...), the same actions real Zott runs for that reaction.

## Bugs found on the way (fixed)
- **The game only reads comma-separated rows** in [Add Ball]/[Linez]. Tab-only rows gave garbage balls and
  long "stick" bands on the body (what the first test showed).
- The first in-game test had props pinned to body balls the Honker omits (group 29); now re-pinned.
- **Two sound lists** (2026-11-29): the .ODD's TXT CODE_SND is a "lite" list (rarer sounds merged: POP and
  POP1 -> POP2, ANGR1/3/4 -> ANGR2, FEAR1-3 -> FEAR5...), the .ODX's is the full one, slot for slot. The first
  editor version wrote the lite list into both files (54 sounds of a Honker-based breed lost) and matched
  donor sounds by lite name. Tricks.cs now keeps both lists and matches by full name; transplant.py
  (prototype) still has the old behaviour. Slowpoke (given Lips' tricks) was repaired.
- Over-tickled (event 17) leads to the explosion (reaction 91) in nearly every breed (Modvark: 236), so a
  trick swap does not change it.

## Tools here
`scp.py`, `scpcode.py`, `transplant.py`, `force_rows.py` (send events to one reaction, for testing),
`icons.ps1` (save and restore desktop icon positions),
`reactions.txt`, `special.txt`, recordings in `rec\`, extra test breeds in `test-breeds\`,
`probe-engine\` (engine that logs action starts).

## Open questions
- What each event number means (only a handful are known).
- Some opcodes (cueCode, alignBallToPt...) and the header numbers 176 / 82.
- Props on very different bodies can still need hand adjustment in the editor (expected).

## Added balls don't turn with the head (2026-11-29)
- Seg07 (around 0x5600): an added ball = its base ball's position + its [Add Ball] x,y,z offset, added in the pet's
  body frame before the whole pet is turned. The offset never rotates with the head, so face balls hung on the
  head (24) with big offsets stay "upright" when an animation rolls the head (Slowpoke on its back while petted).
- [Project Ball] (Seg06 F6_3AE8, rows at LNZ +A366/A368/A36A, max 128) is applied to every animation frame at load,
  in order, in place: ball = anchor + (ball - anchor) * pct / 100 (16-bit integer). A chain "A0,S,0" (copy) then
  "A1,S,k1", "A2,S,k2", "A3,S,k3" puts a spare omitted ball S anywhere as an affine mix of head-locked anchors
  (head 24, nose 37, snout 40, eyeballs 14/15; not the irises, which look around), so S follows every head turn.
  [Move Up/Foward/Sideways] are applied after the projections, so solve with the pre-move anchor positions.
- Slowpoke: snout and ear balls now sit on spare tail balls 44-48 (offsets ~0), also listed in [Head Balls].
  Solver (a throwaway script, not kept) (Newton on the 3 percentages, pick least noise-sensitive chain).
- **Project Ball multiplies in 16 bits**: imul then cwd keeps only the low word, so (ball - anchor) * pct must stay
  under 32768 on every axis in every frame, or the ball jumps for that frame (seen as flicker). First Slowpoke try used
  pcts up to 617 and flickered; now chains use nearby anchors (cheeks 4/5, jowls 30/31, eyeballs 14/15), |pct| <= 186,
  worst product ~5000 at the default pose.
- BDT frames are NOT a fixed 418 bytes in most animation files (extra per-frame data); the editor's ODD76 frame 78
  read happens to land right. A full offline frame replay needs the real frame format first.

## Console requests and launcher options (2026-11-29)
- The main loop F55_28DF reads a request code from the object at DS:811E (+4) and clears it; codes 2..0x13 go
  through a switch. The console's Fullscreen button (F43_0E3C, "Pressed Fullscreen Button") leaves code 9;
  code 2 opens the Toy Options dialog. Writing 9 there from outside starts desktop mode exactly as the button does
  (runtime\Options.cs, ODDBALLZ_START_FULLSCREEN=1, posted 4 s after the first GetMessage/PeekMessage).
- F55_406F switches the main window between +0x65A (playpen) and +0x65C (full screen) by DS:2102.
- ODDBALLZ.INI "Draw Fullscreen Corner" is read at start-up (probably the logo); the runtime clears the corner
  itself unless ODDBALLZ_HIDE_LOGO=0.
- Sound: WAVEMIX is replaced by runtime\Sound.cs (waveOut mixer, 8 channels + 1 for sndPlaySound SND_MEMORY).
  Launcher Options window (launcher\OptionsDialog.cs, Settings.cs -> Data\launcher.ini) passes ODDBALLZ_VOLUME,
  ODDBALLZ_BACKGROUND_SOUND, ODDBALLZ_HIDE_LOGO, ODDBALLZ_START_FULLSCREEN and RECOMP_NOSOUND.

## Desktop-mode extras (2026-11-30, runtime\World.cs)
- Pets are found from the runtime's own desktop picture: 8x8 cells drawn and changed in the last 2.5 s, minus the
  help bar (rows drawn across) and the toy box (a big drawn area); "pet-sized" = at least 64x48.
- Icons: desktop SysListView32 (Progman/WorkerW), rects via LVM_GETITEMRECT through VirtualAllocEx in Explorer.
  Align-to-grid icons placed on an occupied cell get thrown to the first free slot, so a carried icon glides with
  LVS_EX_SNAPTOGRID switched off and is dropped into the nearest free cell before it's switched back on.
- Cursor: posted WM_MOUSEMOVE over see-through areas makes pets look at / follow the pointer everywhere (verified);
  SetCursor is skipped while the pointer is over another program.
- Pet world position: 16-bit x/y at +0x11F/+0x121 of its object (block 0C1 in tests), ~1 unit per pixel; block 064
  (a 4 KB sprite table) has a mirrored screen copy at +0x364/+0x366. Writing either does NOT move the pet.
- Moving a pet: the runtime's hand (World.Hand) posts WM_RBUTTONDOWN/MOUSEMOVE/RBUTTONUP and makes
  GetAsyncKeyState(VK_RBUTTON) report down meanwhile (the game polls it at 134 places); SetCapture is skipped.
  Verified: the pet follows and is thrown on release. Riding on windows uses it (not yet tested by the player).
- A second request 9 while already in desktop mode (or 10 while in the playpen) hides every game window for good
  (process keeps running invisibly). The original button never sends it twice; Options.Poll now drops repeats and
  "start in desktop mode" waits until the playpen is showing and skips if the player already switched (2026-11-30).

## Breed textures (2026-11-30, launcher\BreedTextures.cs)
- Shipped breeds list their own textures in string table entries 1000+ ("feathers.bmp", "cow2.bmp", ...; string
  block 63) and carry them as BMP resources named by stem. The game reads the list at start-up but loads every
  texture from art\textures; a missing one stops it with "File Not Found".
- The editor's Save now packs every texture the breed uses that it doesn't carry yet (BMP resource + list entry);
  Add breeds and Play unpack listed textures missing from art\textures. A breed file without a BMP type can't
  take one (e.g. Grinnz): Embed returns false and the texture stays external.
