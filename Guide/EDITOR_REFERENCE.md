# Editor reference

[← Back to the guide](README.md) · [← Tutorial](STARHONK_TUTORIAL.md)

Everything the [Starhonk tutorial](STARHONK_TUTORIAL.md) doesn't cover.

- [The launcher](#the-launcher)
- [Opening the editor](#opening-the-editor)
- [Balls tab in detail](#balls-tab-in-detail)
- [Info & egg tab](#info--egg-tab)
- [Tricks tab](#tricks-tab)
- [Breed text (LNZ) tab](#breed-text-lnz-tab)
- [Saving](#saving)
- [Hatched and young pets](#hatched-and-young-pets)
- [Sharing breeds](#sharing-breeds)
- [Limits and quirks](#limits-and-quirks)
- [Useful skeleton balls](#useful-skeleton-balls)

---

## The launcher

| Control | What it does |
| --- | --- |
| **Play Oddballz** | Starts the game. The eggs take about 20 seconds to appear in the carton. |
| **Play on** | The screen the game opens on, desktop mode included. Remembered for next time. |
| **Options...** | Sound, display and desktop-mode settings (below). |
| **Add breeds...** | Installs breeds from `.odd` files, a folder or a `.zip`. You can also **drag** them onto the launcher window. Keep each `.ODX` next to its `.ODD`: it holds the full sounds and tricks. A new breed arrives as an unhatched egg. |
| **Disable / Enable** | Takes a breed out of the egg carton without deleting it (it moves to `Data\Game\EGGZ_OFF`) and puts it back. |
| **Reset pet...** | Turns a hatched pet back into a fresh egg. Its save files go to the Recycle Bin; the breed is kept. |
| **Duplicate...** | Copies a breed under a new name and opens the copy in the editor. |
| **Edit...** | Opens the selected breed in the editor. |
| **Show files** | Opens the selected breed's folder. |
| **Open breeds folder** | Opens `Data\Game\EGGZ`, where every breed lives. |

### Options

| Section | Setting | Notes |
| --- | --- | --- |
| Sound | **Play sounds**, **Volume** | |
| Sound | **Keep playing sounds when Oddballz is in the background** | In desktop mode the game is usually in the background. |
| Display | **Start in desktop mode** | Switches to desktop (Fullscreen) mode a moment after the playpen appears. |
| Display | **Hide the www.oddballz.com logo in desktop mode** | |
| Display | **Show tips in the bar at the bottom** | The hints along the bottom of the playpen and of the screen. This is the game's own setting, so it can only be changed while the game is closed. |
| Desktop mode | **Oddballz play with desktop icons** | Now and then a pet pounces on an icon, carries it off and drops it elsewhere. Your icons get moved around. |
| Desktop mode | **Oddballz ride on windows** | A pet standing on a window's title bar rides along when you drag that window. |
| Desktop mode | **Oddballz watch the cursor and windows** | Pets follow the mouse pointer anywhere on the desktop and look up when windows open or close. |

Options take effect the next time the game starts.

---

## Opening the editor

- **The game must be closed** while you edit. The launcher won't let you edit a breed while it's running.
- **Original breeds open read-only.** The title bar says *"original breed: save changes as a new breed"* and
  **Save** is greyed out. You can still try changes and keep them with **Save as new breed**.
- **Closing with unsaved changes** asks first.

---

## Balls tab in detail

### Selecting and moving

- **Click** a ball in the preview or the list. **Drag** the preview to turn the creature, **scroll** to zoom.
- **Added balls can be dragged** in the preview. The offsets update as you drag.
- **Delete** key = **Remove ball** (when you're not typing in a box). **Esc** cancels **Connect to...**.

### The ball fields

| Field | Skeleton balls | Added balls |
| --- | --- | --- |
| **Colour** | 0-255 in the game's palette. **Pick...** shows the palette. | same |
| **Size** | An **adjustment** to the skeleton's own size (-200 to 400). The Honker's head is `-25`: a bit smaller than standard. | The ball's actual size (1-400). |
| **Outline** | Outline thickness, `-1` for none (up to 20). | same |
| **Offset X / Y / Z** | not shown: the animations place skeleton balls | Position relative to the ball it hangs off. **-Y is up**, **-Z is the front**, X is sideways. |
| **Texture** | A texture from the breed's list, or **None (plain colour)**. | same |

> [!TIP]
> **Also every ball that looks like this one** applies a texture change to every ball that currently has the
> same colour and texture as the selected one. It's the quick way to retexture a whole body.

### Textures

- **Add texture...** lists every texture in the game's `art\textures` folder. Choosing one adds it to this
  breed's texture list.
- **Import picture...** converts any PNG, JPG or BMP to the game's 256 colours and adds it to that folder.
- **Tint it with the ball's colour (single-colour texture)** makes a greyscale texture take each ball's colour.
  Leave it off for full-colour pictures.
- **Save** also packs the breed's textures into the breed file, so they travel with it
  ([Sharing breeds](#sharing-breeds)).

### Lines

- **Lines from this ball** lists the bands that start at the selected ball, with their widths.
- **Line colour** `-1` uses the ball's own colour.
- **Start %** and **End %** are the band's width at each end as a percentage of that end's ball size.
- **Remove line** deletes the selected band.

### Removing and restoring

- **Skeleton balls are hidden**, not deleted, because the animations need them. **Show removed balls** lists
  them; select one and press **Restore ball**.
- **Added balls are deleted.** The balls after it are renumbered, and the editor updates every line and
  attachment that pointed at them.
- Removing a ball also removes the balls hanging off it and the lines joined to it. If a hidden ball still had
  a line, the game would keep drawing that band.

### Props (Show prop)

- **Show prop** switches the preview to one prop group: the extra balls the game shows only at certain moments
  (a heart when in love, snow when cold, a costume during a special trick).
- While a prop is shown you can select, move and recolour its balls like any others.
- Choose **None (normal look)** to go back.

---

## Info & egg tab

| Box | Where it shows in the game |
| --- | --- |
| **Description and tips** | The left box of the Oddball's info card. |
| **Notes template** | What "Type your notes here" starts with on the info card. |
| **Playpen hints** | The bar at the bottom of the playpen; one hint per line. |
| **Egg** | The egg in the carton. Click another breed's egg to use it. |

**Add new egg design...** makes an egg from your own picture. The picture is wrapped onto every frame of the
selected egg: in the carton, held, wobbling, and the shell opening.

> [!TIP]
> Use a PNG of an upside-down egg, about **150 × 200 pixels** (3:4), on a **see-through background**. The game
> shows it at about 38 × 50.

---

## Tricks tab

Every breed has its own special tricks: the Honker turns into a blimp, the Zott zaps with its antennae, and so
on.

1. Choose a breed in **Tricks from:**. Its tricks are listed underneath.
2. Press **Use these tricks**.

The trick animations, sounds and costume props come along. This breed then does them in the same situations
the other breed would. Ordinary behaviour (eating, playing, sleeping) and the body's look stay the same.

- The new props appear under **Show prop** in the Balls tab. They're pinned to the same body parts as on the
  original breed. If one doesn't sit right on this body, move or resize its balls there.
- A hatched pet learns the new tricks too when you save, but its training for those reactions starts over.

---

## Breed text (LNZ) tab

This is the text file the game actually reads. Every button in the editor only changes rows in it:

| Section | Holds |
| --- | --- |
| `[Add Ball]` | added balls: base ball, X, Y, Z, colour, outline colour, ..., outline, size, group, texture |
| `[Linez]` | lines: from, to, widths, colours |
| `[Omissions]` | hidden skeleton balls |
| `[Texture List]` | the breed's textures, each with `1` (tinted) or `0` (full colour) |
| `[Ballz Info]` | skeleton balls' colour, outline and size adjustments |
| `[Project Ball]` | moves a ball part way towards another one, in every animation frame |
| `[Little one]` | the name of the young version of the breed text |

You can edit the text directly and press **Apply text to preview**. The rows must stay **comma-separated**;
the game misreads rows separated only by tabs.

> [!NOTE]
> **Added balls don't turn with the head.** Their offsets are measured in the body's frame, so a nose or eyes
> added to the head stay "upright" when the head tips over (when the pet rolls on its back, for example). The
> fix is advanced: place a spare hidden skeleton ball from nearby head balls with `[Project Ball]` rows, and
> hang the added ball off that ball instead. Keep the percentages small, because the game does that maths in
> 16 bits. Slowpoke's face is built this way.

---

## Saving

- **Save** writes everything into the breed: balls, lines, textures, info texts, egg and tricks.
- **Save as new breed** saves the current state under the **New file name** (up to 8 letters) as a separate
  breed. It's handy for trying variations, and the only way to keep changes to an original breed.
- **Breed name** is the name the game shows. You can change it before saving.

---

## Hatched and young pets

- **A hatched pet keeps the look it hatched with.** The game saves each pet's colours and textures. When you
  save a breed whose pet has hatched, the editor asks whether to **update that pet to the new look**.
  - Say **yes**, or your changes only show on new eggs.
  - Changing the ball list without updating can put the pet's old colours on the wrong balls.
  - The pet keeps everything it has learned. Its old save stays as a `.before-edit` file.
- **Young pets grow into their design.** While a pet is young the game blends its look with the breed's young
  version. Saving copies your ball settings into the young version, so a young pet already follows your
  design. It still has a bigger head and is smaller overall until it grows up. The preview always shows the
  grown-up look.
- **Reset pet...** in the launcher starts a breed over as a fresh egg.

---

## Sharing breeds

- A breed is one folder in `Data\Game\EGGZ`. The files to share are its **`.ODD`** (look, info, egg) and
  **`.ODX`** (full sounds and tricks). The `.INI`, `.sav` and `.RMB` files belong to your own pet; leave them
  out.
- **Custom textures travel inside the `.ODD`.** Saving packs them in, and **Add breeds** (and every **Play**)
  writes them back into the game's texture folder. Without them the game stops with *"File Not Found"*.
  - A few original breed files (Grinnz, for example) have no room for packed textures. A copy of one of those
    still needs its custom `.BMP` files shared separately, next to the `.ODD`; **Add breeds** picks them up
    from there.
- Breeds are built from Oddballz's own data, so share them only with people who own the game.

---

## Limits and quirks

- **At most 255 balls** per breed.
- **File names** are up to 8 letters or digits (the game is from 1996).
- **Not reproduced in the preview:** fuzzy edges. Head and leg stretch settings are approximate. The game is
  the final word on how a breed looks.
- **Ball numbers change** when you delete an added ball; the editor renumbers everything that refers to them.

---

## Useful skeleton balls

| Number | Name | Notes |
| --- | --- | --- |
| 2 | belly | the body's centre; a good ball to texture first |
| 3 | butt | |
| 6 | chest | |
| 14, 15 | eyeL, eyeR | |
| 24 | head | hang antennae, horns, noses and ears here |
| 27, 28 | irisL, irisR | |
| 36 | neck | |
| 37 | nose | removing it also removes what hangs off it |
| 40 | snout | |
| 49-54 | toeL1-3, toeR1-3 | |
| 57-62 | whiskerL1-3, whiskerR1-3 | |

The full list is in the editor's ball list. Tick **Show removed balls** to include hidden ones.
