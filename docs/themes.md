# Make a theme

A Marquee theme is a folder containing `layout.yaml` and any pictures, videos,
fonts or shaders it uses. You can make it in the visual editor, write the YAML
yourself, or switch between the two. Start with the editor to see your changes
as you make them.

## Start a theme

Choose **New theme…** from the editor's window bar or the tray menu. The start
screen offers **Blank**, **Gaming stats** and **System monitor**, with previews.
Choose a starting point and give your copy a name. It goes into
`%LOCALAPPDATA%\Marquee\themes`, arranged for the screen's current landscape or
portrait orientation. **Open one of yours** opens an existing theme folder
instead of making a copy.

To edit the current theme, use **Edit theme…** in the tray or run `marquee edit`.
You can also give the command a theme name or folder. Installed examples are
read-only: accept the editor's offer to make a copy, or open one read-only to
look around and use **Make a copy to edit** later.

When ready to use your theme, choose **Show on screen**. This sets the theme in
`config.yaml`; the running tray switches to it. The screen then follows each
successful save. If the status says **Tray not running**, you can still design
on the editor's canvas, but the tray must be running to drive the screen.

## Add things

**Add** opens **Add a module**, a gallery of ready-made widgets and groups.
Browse **Numbers**, **Gauges**, **Graphs**, **Time**, **Pictures**, **Shapes**,
**My modules** or **Blank widgets**. The previews show how modules look with
readings; graphs can use sample history when live history is not available.

Click a module to place it in the middle of the canvas, or drag its picture to
the spot you want. Picture and video modules ask for a file first and copy it
into the theme. A module can contain several widgets: for example, a reading
and its label. Once added, those widgets are editable like anything else.

For a first experiment, add a temperature dial, then select it and change the
reading it shows. Build a small arrangement before filling the whole screen;
it is easier to judge spacing and type size with a few items.

## Arrange the canvas

Click a widget to select it, drag to move it, and use its handles to resize or
rotate it. Shift-click adds to or removes from the selection; dragging on empty
canvas selects a box. Snap guides help line up nearby edges and centres. Hold
Alt to place freely, or Shift to keep resize proportions and snap rotation to
15-degree steps. Escape cancels a drag. Arrow keys move by one pixel, or ten
with Shift.

Use **Align** for alignment and distribution. **Fit**, **100%** and **200%**
change your view without changing the theme. Select related widgets and choose
**Group** from the context menu, or press Ctrl+G. Ctrl+Shift+G ungroups them.
Groups grow when you move or resize children beyond their bounds. If longer
text needs more space, enlarge its box so the group grows with it.
Dragging the group moves it together; double-click, or Ctrl+click, to pick a
widget inside and move that widget.

Open **Layers** from the window bar when overlapping items are hard to select.
Its tree lets you select, reorder, rename, hide and lock items, and see which
widgets belong to a group. Background layers sit behind the widgets. Keep
decorative items behind readings so they do not obscure them.

## Adjust in the properties panel

Select a widget to see **Properties**. The basic controls at the top cover
**What it shows**, colour and size. **More styling** groups further controls
under plain headings such as **Text**, **Fill and border**, **Effects**,
**Position** and **Motion**, depending on the item. **Every setting as written
in layout.yaml** exposes the YAML names when you need the full detail. Expand
the sections you need; styling sections start collapsed and remember how you
leave them during the session.

For a reading, open the value picker from **What it shows**. Sensors have plain
names such as **CPU temperature**, grouped into categories including CPU, GPU,
Memory and Gaming, with their current readings. The categories start collapsed
each time the picker opens. Search the list to narrow it. The picker also
offers **Number** for a fixed value and **Advanced** for an expression. Where a mapping is offered, **From low** and **From high** describe
the input range, and **To low** and **To high** describe the output range.

In text, **Insert value** adds a reading, **Time** or **Date** as a chip among
your words. Time and date offer formats with previews. Select a chip to change
its format, such as the number of decimal places, or remove it. This lets a
label say “CPU” beside a live temperature without writing placeholder syntax.

A clock (text that shows only the time and date) offers **Time format** and
**Date format** instead: 12-hour or 24-hour, with or without seconds, and a
long, short or month-and-day date, or the weekday. Select a group that holds a clock, such as
the **Clock and date** module, and the same choices change every clock inside it.

## Units and decimals

To show a clock reading of **2345 MHz** as **2.35 GHz**, select a single value
widget and choose your clock reading in the **What it shows** picker. In
**Value format**, set **Decimals** to **2**, enter `GHz` in **Unit suffix**,
choose **÷1000: MHz→GHz, W→kW, MB→GB** under **Scale**, then press **Apply**.
You do not need to write a format string.

Choose **0–3** decimal places; an unset choice shows **Default (up to 2)**. Choose
**None** under **Scale** to remove scaling. Enter the suffix yourself: scaling
does not choose or change the unit label. The **Raw format** text box remains
available for manual editing. If a format is custom, choosing settings leaves
it intact until you explicitly press **Use these number settings** to replace it.

The editor writes the equivalent of this complete layout fragment:

```yaml
canvas: { orientation: landscape }
widgets:
  - type: value
    at: [0, 0]
    size: [300, 60]
    source: gpu.clock
    format: '{0:0,.00} GHz'
```

`gpu.clock` is an example source key; choose your actual clock reading in the
picker. The comma in this format divides only the displayed number by 1000.
This also applies to a `{0}` span in a value widget: the source stays unchanged
and smoothing is preserved. Warning and when rules still compare the reading
in MHz. Keep their thresholds unchanged.

For ordinary text, insert a clock reading chip, choose **÷1000: MHz→GHz,
W→kW, MB→GB** from its **Scale** submenu, choose **2 decimals**, and type
` GHz` after the chip. This produces the equivalent text template
`{(gpu.clock) / 1000:0.00} GHz`, which also displays **2.35 GHz**. Ordinary text
chips use division in their expressions; the unit text is separate from the chip.

Styled text spans use the same chip controls. For a `{0}` span in a value
widget, the same choices and suffix produce `{0:0,.00} GHz`. If its custom
format disables **Scale**, choose decimals first to replace that numeric
pattern and enable scaling.

÷1000 divides by exactly 1000, so it suits readings already in MHz, W or decimal MB.
A byte count needs the `bytes` helper, which scales by 1024 and picks the unit.

## Graph scale values and gridlines

A graph can describe its top and bottom values and interior gridlines with an
optional `scale` mapping. Both labels use the graph's `format`; units must be
written explicitly, such as `"{0:0}%"` or `"{0:0}°"`. Without a format, values
use up to two decimal places (`0.##`). Existing helpers such as `bytes` and
`duration` also work. One format and scale apply to every series.

```yaml
canvas: { orientation: landscape }
widgets:
  - type: graph
    at: [20, 20]
    size: [300, 120]
    source: cpu.load
    min: 0
    max: 100
    format: "{0:0}%"
    scale:
      enabled: true
      labels: true
      gridlines: 3
      color: "#FFFFFF26"
      label_style: { size: 12, color: "#FFFFFF" }
```

Endpoints follow `min` and `max`, or the automatic plotted range when omitted.
An empty `scale: {}` enables both labels and three faint, one-pixel gridlines.
`gridlines` accepts 0–20 interior lines, dividing the height into one more band
than the line count. Use `gridlines: 0` for labels only or `labels: false` for
lines only. `label_style` can name a style or set letter-style keys inline,
including `extends`; directly written box/layout keys are rejected and inherited
ones are ignored. An omitted label style is empty.

For how `scale` interacts with `grid`, see the [graph scale reference](themes-reference.md#graph-scale).

## Colours, fonts and styles

Click a colour swatch to choose a colour. Paints that support gradients offer
**Linear** and **Radial**: edit colours and stops, then adjust the angle or
centre and radius. Text colour, box fill and border are separate settings. For
gradient letters, use the text fill setting rather than the box's fill.

In the colour picker, type a whole number from 0 to 100 in **Opacity** beside
the transparency strip. Press Enter or leave the field to apply it: 0% is
fully transparent and 100% is fully opaque. The strip, percentage and hex
box update together. Properties shows a percentage beside colours that are
not fully opaque, for example `#FF0000 · 50%`.

Colour opacity is stored as the final two digits of `#RRGGBBAA`: `00` is
transparent and `FF` is opaque. Setting red to 50% writes `#FF000080`;
the percentage display is rounded because alpha has 256 possible values.
Opaque colours use `#RRGGBB`, and theme files also accept `transparent`.
Quote hex colours in YAML so that `#` is not treated as a comment.

**Opacity** changes just that colour, including an individual gradient
stop. **Widget opacity** affects the whole widget, including its colours
and contents: 0% hides the widget and 100% is fully opaque, applying no
additional fading. This setting still uses the `opacity` theme key with
values from 0 to 1; for example, 50% is stored as `opacity: 0.5`.
Shader input colours use RGB only and have no colour opacity field.

Choose a font available on the PC, use the built-in Inter, or import a font
file into the theme. A system font name relies on the receiving PC having that
font; a theme-local file travels with the theme. Check that you have permission
to share any font file you include.

Select a widget and use **Save as style…** to name its styling. Select another
widget and choose that **Named style** to reuse it. The **Styles** panel lets
you edit, rename and delete named styles. Editing one updates its users, while
settings explicitly overridden on a widget remain its own. **Clear overrides**
returns those settings to the named style. Deleting a named style copies its
appearance into its users, keeping their look.

For a one-time transfer, **Copy style** (Ctrl+Shift+C) and **Paste style**
(Ctrl+Shift+V) copy styling onto the selected widgets. Use a named style when
you want later shared edits; use a copy when the widgets should evolve separately.

## Make it react

Under **Rules**, choose **Add rule**. Conditions are **above**, **below**,
**equals** and **stale**. Above and below compare numbers; equals can compare
a number or text. Stale handles a reading that is missing or no longer fresh.
Choose a named style or **Custom** styling for the matching state.

For example, set a value widget's source to **CPU temperature**, add **above**
`80`, and choose a red colour in the rule's custom styling. The condition is
strictly greater than 80. Rules apply in order, so later matching rules can
replace earlier settings; drag to reorder them.

When the source uses one sensor, **Try a value** lets you sweep a test reading
across the threshold. The **Test values** panel also lets you pin values and
simulate **Stale** or **Missing**, or freeze the preview's clock. Watch the
canvas and matching-rule indication. **Unpin** or **Unpin all** returns to
live readings. Pins are preview values, not measurements of your hardware;
the panel identifies whether readings come from **Tray**, **Local**, **Sample**
or **Pinned** sources.

For missing-reading warnings and HWiNFO fallback, see the [sensor key reference](keys.md#missing-and-stale-readings).

## Choose a background

Open **Layers**, then **Add layer ▾** in its **Background** section to open the
**Backgrounds** gallery. A selected layer also has a **Backgrounds** button in
Properties for replacing it. **Moving** contains live previews of the shipped
shaders: **Aurora**, **Slow waves**, **Plasma**, **Starfield**, **Gradient drift**
and **Nebula**. Choose one, then select its background layer to adjust it.

The annotated moving backgrounds have colour swatches, a steady speed slider
and a strength slider. **Reacts to** chooses a reading, with a **Calm** to
**Busy** meter showing the response. Choose **Nothing** for a calm background
without a sensor binding. Changing a reaction affects the picture's colour,
brightness or strength while its motion keeps a steady pace.

The cost bar gives a plain verdict: **Light. The screen keeps up easily.**,
**Heavy. Lower its quality if the screen stutters.**, or **Too heavy. The screen
will skip it.** Lower **Quality** to render at a smaller scale. This is an
estimate of shader work, so also judge the result on the screen.

**Still** offers **Colour**, **Gradient**, **Picture…** and **Video…**.
Images and videos are imported into the theme. Backgrounds can combine fill,
image, video and shader layers; their order determines what covers what.
Under **More backgrounds**, **Import a shader file…** adds your own shader.

Select an editable background in the layer list or click its exposed canvas
area. Foreground widgets win ordinary clicks; use the layer list to reach a
covered background. Backgrounds are selected one at a time and stay in their
own stack behind all widgets. Drag the interior to move, an edge or corner to
resize, or the rotation handle to turn it. Hold Shift to keep proportions when
resizing or turn in 15-degree steps; hold Alt to bypass snapping. Escape cancels
the gesture without changing YAML. Release to make one undo step; Ctrl+Z undoes
and Ctrl+Y redoes its geometry. Videos keep playing during the preview.

In YAML, image, video, fill and shader layers all accept optional placement:

```yaml
background:
  - fill: "#101018"
  - video: clips/loop.mp4
    at: [120, 80]
    size: [640, 360]
    rotate: -8
    fit: contain
```

- `at` sets the unrotated top-left in canvas-relative pixels; the default is `[0, 0]`.
- `size` sets the box's width and height; omitted, it follows the full canvas size.
- `rotate` turns the box clockwise around its centre; the default is zero degrees.

Without `at`, `size` or rotation, a background keeps its old framing when the theme
is resized or cropped, while one with `at` or `size` (even `at: [0, 0]`) follows the
same transform as widgets.
Nonzero `rotate` also uses the widget transform.
`size` is independent of `at`, so a layer with `at` but no `size` stays canvas-sized
and can extend past the edge.

See the [background reference](themes-reference.md#background-layers) for ranges.

## Keep your own modules

Select a widget or group and click **Save as my module…** in Properties, then name it.
It appears under **My modules** in the Add gallery. This is useful for a small
arrangement you want in several themes, including its styling and assets.

Right-click a saved module in the gallery for **Rename…** or **Delete module**.
Adding it to a theme copies its files into that theme, so the new instance is
editable independently. Your module collection lives in
`%LOCALAPPDATA%\Marquee\modules`; your themes live in the separate `themes`
folder.

## Set the LED ring

Click empty canvas to see **Theme settings**, then expand **LED ring**.
Set **Ring colour**, **Ring effect**,
**Effect speed** and **Ring brightness**. Effects are `static`, `breathe`,
`spin` and `rainbow`; brightness runs from 0 to 100. **What it shows** chooses
the source for the ring's rules. For example, a calm teal breathing ring can
turn red above a CPU temperature threshold.

The ring's rules use the same conditions as widget rules, but change ring
colour, effect, speed or brightness. Watch the animated preview strip while
adjusting them, and use test values to check thresholds.

The screen obeys the `ring:` setting in `config.yaml`: `ring: theme` allows the
theme's ring, `ring: off` keeps it dark, and a quoted colour such as
`ring: "#3A7BFF"` forces a steady colour. The editor shows an override notice
when configuration overrides the theme. With no theme ring block and the
configuration set to `theme`, the default is warm white at 40% brightness.

## Theme settings

Click empty canvas to see **Theme settings**. **Screen orientation** selects landscape
(1920 × 480) or portrait (480 × 1920); changing it offers to rearrange widgets.
The theme's orientation describes its layout; the screen's orientation setting
describes its physical mount. A note appears in Theme settings when they differ.
A theme fits both the unflipped and flipped versions of its orientation.
Use **Change screen setting…** only when the new setting matches how the screen
is mounted, because changing it just to fit a theme turns the picture sideways.
A confirmed change picks the unflipped orientation, so use the tray's
**Orientation** menu for an upside-down mount.

Under **More styling**, expand **Motion**. **Frames per second** controls
`canvas.fps`, from 1 to 60, with a default of 30. Start
at 30 and lower it if an animation costs too much. A configured `fps` in
`config.yaml` overrides the theme's rate. Shader quality and theme frame rate
are separate controls: one changes rendering detail, the other frame frequency.

## Saving and recovery

The editor autosaves changes to `layout.yaml` after a short pause; a drag becomes
one undo step and is saved after you release it. Watch **Saving…**, **Saved** or **Not saved** in
the window bar. Open the save status for details if saving fails. Ctrl+Z undoes
and Ctrl+Y redoes changes. Undo also changes the saved theme, so a screen
showing it follows that change.

If the editor closes before saving its latest changes, reopening the theme
offers crash recovery when a recovery copy is available. Restoring is undoable.
A **Crash recovery is off** notice means the recovery store could not be used;
do not assume unsaved edits will survive in that case.

You may edit `layout.yaml` by hand while the editor is open. A valid external
save reloads as one undo step. If it cannot load, editing pauses and the last
good preview remains while you fix the file. **Keep editing in your text
editor** lets you continue there. **Revert to opened version…** in the theme
menu returns to the version from when you opened the theme; Undo can bring
your subsequent changes back.

## Sharing a theme

In the editor, choose **Export theme…** in the window bar beside **Layers**.
You can also open the theme-name dropdown at the top left and choose
**Export theme…**. Choose where to save `<theme>.zip`.
The ZIP uses the editor's current text, including
edits that haven't been saved yet, and the assets it references. Export does not
force a save or delete unused files from your source theme. Export includes any
file in the theme folder that the layout mentions by name, not only images,
videos, shaders and fonts. It refuses hidden or system files, ZIPs, backups,
temporary files, symbolic links, junctions and other non-cloud reparse points.
Cloud placeholders, such as OneDrive files, are allowed.
System fonts are not automatically bundled; a referenced font file inside the
theme is included.

To receive a theme, choose **New theme…**, then **Import theme…** on the start
screen, or choose **Import theme…** in the tray menu. Select the ZIP directly;
do not unzip it manually. The archive must contain `layout.yaml` at its root,
or inside a single wrapper folder. Marquee validates it before installation.
An invalid ZIP shows its diagnostics and installs nothing. Validation errors
must be fixed; warnings can accompany a successful import or export. Only `layout.yaml`
and referenced image, video, font and shader files are installed; the import report
lists any skipped files. Export can include other files the theme mentions, but
import drops them: only image, video, font and shader files survive an
export/import round trip alongside `layout.yaml`. Only import ZIPs you trust:
an imported theme's shaders and videos run as soon as it opens in the editor preview.

Imports go into `%LOCALAPPDATA%\Marquee\themes`. If the name already exists,
choose **Rename**, **Replace** or **Cancel**. With **Replace**, the imported folder
takes the old one's place, removing files left over from the old version. If the
theme is open in an editor, close that editor and retry, or import under another
name. If a file being shown on screen prevents replacement, switch themes from
the tray, then retry.

Access-denied errors identify the location Marquee could not access and the reason;
check that location's permissions before importing again. A temporarily locked file
may be held by another program. Retry the import after the lock clears. These
errors end the current import attempt; choose **Import theme…** again to retry
with the same name.

After an interrupted replacement, recovery restores the old theme if the new
one has not been put in place. If the new theme is already in place, recovery
keeps it and removes the backup. If it can't tell where a backup belongs, it
leaves the old theme in
`backup` inside a `.marquee-import-…` folder in your themes folder. These
folders don't appear in the theme list. If it can't remove a backup after a
successful import, it shows you where the backup is kept.

An import from the start screen or tray opens the resulting theme in the editor.
The imported theme appears in the tray's theme list the next time you open the menu;
import never switches which theme is active or changes `config.yaml`. Replacing
the active theme updates what is on screen, and later editor saves continue to
update it.
**Add image…** and **Add video…** add individual assets to the open theme;
use **Import theme…** for a complete theme ZIP.

You can also share themes from a normal, non-administrator terminal. Export
takes a folder path, rather than a theme catalog name:

```powershell
marquee theme export .\my-theme
marquee theme export .\my-theme .\shared-theme.zip
marquee theme import .\shared-theme.zip
marquee theme import .\shared-theme.zip --name my-theme-copy
marquee theme import .\shared-theme.zip --replace
```

Without an output path, export writes `<folder-name>.zip` in the current
directory. To overwrite an existing ZIP, add `--replace` to the export command.
Import's `--name` chooses the installed name; `--replace` permits replacing an existing
theme under that name. Both commands refuse to run elevated.

The commands never prompt, so they can run in scripts. A collision exits with
code `1` and guidance to use `--name` or `--replace` as appropriate. Success,
including success with validation warnings, exits `0`; invalid input, refused
operations, I/O failures and locks exit `1`; command usage errors exit `2`.

## Write YAML by hand

Create a folder such as `%LOCALAPPDATA%\Marquee\themes\my-first-theme` and put
this in its `layout.yaml`:

```yaml
canvas:
  orientation: landscape
  fps: 30
background:
  - fill: "#101820"
widgets:
  - type: text
    at: [40, 40]
    size: [600, 100]
    text: "Hello, Marquee"
    style:
      size: 48
      color: "#36D1DC"
```

Use spaces for indentation and quote hex colours so YAML does not read them
as comments. Keep referenced assets inside the theme folder. From PowerShell,
check the folder with:

```powershell
marquee validate "$env:LOCALAPPDATA\Marquee\themes\my-first-theme"
```

Validation lists errors and warnings with file locations. An error gives a
nonzero exit code. Validation needs no connected screen.

For VS Code with its YAML extension, associate the file with
[`layout.schema.json`](layout.schema.json) for completion and validation.
In a repository theme under `themes/my-first-theme`, the first line can be:

```yaml
# yaml-language-server: $schema=../../docs/layout.schema.json
```

For a theme elsewhere, change that path to your local copy of the schema or
`https://raw.githubusercontent.com/madjagstudio/marquee/main/docs/layout.schema.json`.
The [theme reference](themes-reference.md) lists every layout key, allowed
value and default. The [sensor key reference](keys.md) explains the readings,
their units and sources.

## Write your own moving background

If you write SkSL, start with the shipped [Aurora shader](../themes/backgrounds/aurora.sksl).
Its leading comments describe the editor controls:

```glsl
// @name Aurora
// @control tint colour "Colour" default #36D1DC
// @control speed number 0.1..3 default 1 "Speed"
// @control strength number 0..1 default 0.8 "Strength"
// @reacts heat "Warmer and brighter as it gets busy"
```

Put these annotations before the shader code. `@name` names the background;
`@control` connects a uniform to a colour or numeric control, with its default
and numeric range; `@reacts` names the uniform driven by **Reacts to**. Aurora
declares `tint` as `float3` and `speed`, `strength` and `heat` as `float`.
Marquee supplies `time` and `resolution`. Aurora uses `heat` between 0 and 1
to warm, brighten and enlarge its bands.

Keep speed constant, never bound to a reading. Multiplying elapsed `time` by
a live value changes the animation's phase whenever that value changes, making
the picture jump. Drive colour, brightness or strength with readings instead.
The annotated controls keep their values constant except for the reaction
uniform. A shader without annotations still works: its uniforms are listed
for editing with the value picker. Check its cost hint after importing it and
adjust its scale if necessary.
