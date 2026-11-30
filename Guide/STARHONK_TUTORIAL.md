# Tutorial: making Starhonk

[← Back to the guide](README.md) · [Editor reference →](EDITOR_REFERENCE.md)

In this tutorial you turn a copy of the Honker into Starhonk. Along the way you use every basic tool in the
editor:

| Step | What you do | Tool you learn |
| --- | --- | --- |
| [1](#step-1-duplicate-a-breed) | Copy the Honker | **Duplicate...** |
| [2](#step-2-find-your-way-around) | Look around the editor | the preview and the ball list |
| [3](#step-3-give-the-body-a-starfield-texture) | Starfield body | **Add texture...**, **Import picture...** |
| [4](#step-4-add-two-antenna-tips) | Antenna tips | **Add ball**, offsets |
| [5](#step-5-connect-the-antennae) | Antenna stalks | **Connect to...**, lines |
| [6](#step-6-remove-the-big-nose) | Remove the honker nose | **Remove ball**, **Restore ball** |
| [7](#step-7-add-a-small-nose) | A small yellow nose | **Add ball** again |
| [8](#step-8-save-and-play) | Hatch it | **Save**, **Play Oddballz** |

---

## The ideas behind it

A few things make every step below easier to follow.

- **Everything is balls.** Every Oddball is drawn as a set of balls.
  - **Balls 0 to 66 are the skeleton.** Every breed has them, and the game's animations move them.
  - **Added balls** come on top (number 67 and up). Each one **hangs off another ball** and moves with it.
    Antennae, spots, ears and toes are usually added balls.
- **Lines** are the tapered bands drawn between two balls: legs, necks, antenna stalks.
- **Removing** a skeleton ball **hides** it, because the animations still need it. Removing an added ball
  **deletes** it. Either way, balls hanging off it and lines joined to it go too.
- **Props** are extra balls the game shows only at certain moments: a heart when in love, snow when cold,
  a costume during a special trick. The **Show prop** box lets you see and edit them; normally they're hidden.
- **Nothing is written to disk until you press Save.**

---

## Step 1: Duplicate a breed

1. Start **Oddballz.exe**.
2. In the list of breeds, select **Honker**.
3. Press **Duplicate...**.
4. Fill in the two boxes:
   - **Name of the new breed:** `Starhonk`. This is what the game shows.
   - **File name (up to 8 letters or digits):** `STARHONK`. The game is from 1996 and needs short file
     names.
5. Press **Duplicate and edit**.

The copy appears as a new unhatched egg in the carton and opens straight in the editor.

![The copy open in the editor](images/01-duplicate.png)

---

## Step 2: Find your way around

| Part of the window | What it does |
| --- | --- |
| **Preview** (left) | **Drag** to turn the creature. **Scroll** to zoom. **Click** a ball to select it; the selected ball gets a dashed yellow ring. Added balls can be **dragged** to move them. |
| **Ball list** (right) | The same balls by number and name. Selecting here selects in the preview too. |
| **Ball fields** | Colour, size, outline and texture of the selected ball; for added balls also its offsets. |
| **Lines from this ball** | The lines (bands) that start at the selected ball. |
| **Bottom bar** | **Breed name**, **Save**, and **Save as new breed** with its file name. |
| **Status line** (very bottom) | Says what the last action did, and **Not saved yet** while there are changes. |

> [!TIP]
> Typed values apply as soon as you stop typing (or press Enter). You don't need to confirm them.

---

## Step 3: Give the body a starfield texture

1. **Click the belly** in the preview (or select **2 belly** in the list).
2. Press **Add texture...**.
3. Press **Import picture...** and choose a picture. Starhonk uses
   [`images/stars.png`](images/stars.png), a small starfield.
   - Any PNG, JPG or BMP works. The editor converts it to the game's 256 colours and saves it in the game's
     texture folder (`Data\Game\ART\TEXTURES\STARS.BMP`).
4. Leave **Tint it with the ball's colour (single-colour texture)** unticked. The stars have their own
   colours.
   - Tick it for greyscale patterns (fur, scales, spots) that should take each ball's own colour.
5. Press **Use this texture**.
6. Back in the Balls tab, tick **Also every ball that looks like this one**, then choose the stars texture in
   the **Texture** box.
   - This changes all 16 body balls that shared the belly's look in one go, instead of one ball at a time.

The status line says **Textured 16 balls. Not saved yet.**

![The body textured](images/02-texture.png)

---

## Step 4: Add two antenna tips

1. Select the **head** (ball **24**).
2. Press **Add ball**. A new ball appears above the head, hanging off it.
3. Set its look:
   - **Colour:** press **Pick...** and click a yellow (Starhonk uses colour **55**).
   - **Size:** `18`.
4. Place it. Either **drag it** in the preview, or type the **Offset** fields:

   | Offset | Value | Meaning |
   | --- | --- | --- |
   | X | `30` | sideways |
   | Y | `-70` | up (**negative Y is up**) |
   | Z | `10` | slightly back (**positive Z is towards the back**) |

5. Select the **head** again, press **Add ball**, and make the second tip the same way at
   **-30, -70, 10**.

> [!NOTE]
> New balls get the next free numbers. The Honker already has many added balls, so in the pictures the tips
> are numbered 199 and 200 and named "added 133" and "added 134".

![Two antenna tips added](images/03-add-balls.png)

---

## Step 5: Connect the antennae

1. Select the **head** and press **Connect to...**.
2. Click one antenna tip in the preview. A line now joins the head to the tip. (Press **Esc** to cancel
   connecting.)
3. Under **Lines from this ball**, select the new line and set:

   | Field | Value | What it does |
   | --- | --- | --- |
   | **Line colour** | `55` | the stalk's colour (`-1` uses the ball's own colour) |
   | **Start %** | `12` | width at the head, as a percentage of the head's size |
   | **End %** | `40` | width at the tip, as a percentage of the tip's size |

   So the stalk starts thin at the head and widens a little towards the tip.
4. Do the same for the second tip.

![The antennae connected](images/04-connect.png)

---

## Step 6: Remove the big nose

1. Select the **nose** (ball **37**).
2. Press **Remove ball** (or the **Delete** key).
   - The 8 balls hanging off the nose go with it.
   - So does the line joining it to the snout. That line is what draws the Honker's long honker; the game
     would keep drawing it even with the nose ball hidden.
3. The six **whisker** balls (**57** to **62**) sat around the old nose. Remove them the same way.

> [!TIP]
> Removed skeleton balls aren't gone. Tick **Show removed balls** to see them in the list, select one and
> press **Restore ball** to bring it back. Its lines don't come back with it; reconnect them with
> **Connect to...**.

---

## Step 7: Add a small nose

1. Select the **head**, press **Add ball**.
2. Make it a small yellow nose:

   | Field | Value |
   | --- | --- |
   | Colour | `55` |
   | Size | `16` |
   | Offset X, Y, Z | `0`, `4`, `-62` (negative Z is towards the front) |

![The big nose replaced by a small one](images/05-remove.png)

---

## Step 8: Save and play

1. Press **Save**. The status line says **Saved Starhonk.**
2. Close the editor.
3. Press **Play Oddballz** in the launcher.
4. Drag the **Starhonk** egg out of the carton. It hatches with its new look.

![Saved](images/06-saved.png)

### The finished Starhonk

| Three-quarter | Front | Side |
| :---: | :---: | :---: |
| ![Three-quarter view](images/final-34.png) | ![Front view](images/final-front.png) | ![Side view](images/final-side.png) |

---

## Where to go next

- Change the egg, the info card or the playpen hints in the **Info & egg** tab.
- Give Starhonk another breed's special tricks in the **Tricks** tab.
- Read why a hatched pet doesn't change when you edit its breed, and how the editor fixes that.

All of that is in the **[Editor reference](EDITOR_REFERENCE.md)**.
