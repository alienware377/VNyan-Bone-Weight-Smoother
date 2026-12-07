# Bone Weight Smoother for VNyan

![Bone Weight Smoother](docs/bone-weight-smoother.png)

**Smooths choppy bone weights on your [VNyan](https://suvidriel.itch.io/vnyan) avatar, live, so
skin and clothes bend softly instead of creasing or tearing where a bone's influence stops dead.**

Some avatars (often after merging rigs, re-rigging, or quick weight painting) have spots where a
vertex follows a bone while the vertex right next to it doesn't follow that bone at all. When the
bone moves, you get a hard crease, a jagged step or a little tear along that line. Bone Weight
Smoother finds those hard edges on the loaded avatar and blends the weights out over a few
neighbouring vertices.

It only changes a copy of each mesh in memory. Your avatar file is never touched, and reloading
the avatar brings the original weights back.

## What it does

1. **Finds the hard edges:** a vertex where a bone has at least the *Boundary threshold* weight,
   right next to a vertex where that same bone has no weight at all.
2. **Grows the area** around them by *Smooth radius* steps (from vertex to neighbouring vertex).
3. **Blends** the weights in that area with their neighbours, *Iterations* times, by *Blend
   (lambda)* each pass.
4. **Tidies up:** drops tiny leftover weights, keeps at most *Max bones / vertex* bones on each
   vertex, and makes every vertex's weights add up to 1 again.

Only the area around a hard edge is smoothed. Everywhere else the weights stay as they were. If
smoothing a spot would pull the mesh into a spike in the current pose, that spot keeps its
original weights.

## Features

- **Auto-run on avatar load:** checks the scene for new skinned meshes (your avatar's body,
  clothes, hair...) about once a second and smooths each one once.
- **Seam safe:** vertices that sit on the same spot with similar weights (UV seams, split
  normals) are smoothed together, so seams don't open up.
- **Layer safe:** separate layers that only touch, like a frill on a sleeve, keep their own
  weights.
- **Protect non-manifold edges:** vertices on an edge shared by 3 or more triangles (messy
  topology where separate sheets of mesh meet) are left alone, so weights can't bleed from one
  sheet into another.
- **More than 4 bones per vertex:** the smooth blends are kept up to your *Max bones / vertex*
  (8 by default). When a mesh ends up with more than 4, the plugin switches Unity's skin weight
  quality to Unlimited so they aren't cut back to 4.
- **Only smooth selected meshes:** pick exactly which meshes (body, clothes, hair...) get smoothed.
- **Status line:** tells you what happened, for example how many hard-edge vertices were found,
  how many vertices were rewritten, the most bones on one vertex, and how many vertices were
  protected.
- **Remembers your settings:** sliders, ticks and your mesh selection are saved in VNyan's
  settings when VNyan closes.
- **Update button:** see [Updates](#updates).

## Requirements

- VNyan on Windows, with third-party plugins allowed
  (**Settings > Misc > Allow Third Party Plugins**).
- Avatar meshes the plugin can read. If a mesh was built without Read/Write enabled, the plugin
  can't see its weights: that mesh is skipped, with a note in the status line and VNyan's log.

## Install

1. Download **`VNyan-Bone-Weight-Smoother-v1.1.0.zip`** from
   [Releases](https://github.com/alienware377/VNyan-Bone-Weight-Smoother/releases) and unzip it.
2. Close VNyan (it locks its plugin files while it's open).
3. Double-click **`install.bat`**. It looks for VNyan by itself and asks you to confirm, or asks
   you to **open your VNyan folder** (the one with `VNyan.exe` inside it). It only asks for admin
   rights if that folder is write-protected.
4. Start VNyan, open the **Plugins** window and click **Bone Weight Smoother**.

The installer copies two files into `<your VNyan folder>\Items\Assemblies\BoneWeightSmoother\`
and checks that both copied correctly:

| File | What it is |
|---|---|
| `VNyanBoneWeightSmoother.dll` | the plugin itself |
| `BoneWeightSmoother.vnobj` | the plugin's window |

Prefer doing it by hand? Copy the `BoneWeightSmoother` folder from the zip into
`<your VNyan folder>\Items\Assemblies\`.

## Usage

Load your avatar. With **Auto-run on avatar load** ticked (it is by default), the avatar is
smoothed within about a second, and you don't need to open the window at all.

Open the window from the **Plugins** window to see the status line or change settings. Drag it
by its background, and close it with the **X** at the top right.

### Settings

| Setting | Range | Default | What it does |
|---|---|---|---|
| **Boundary threshold** | 0 to 0.2 | 0.03 | How much weight a bone needs on a vertex, next to a vertex with none, to count as a hard edge. Lower finds more edges. |
| **Max bones / vertex** | 4 to 12 | 8 | The most bones one vertex may keep after smoothing. Above 4 keeps the blends smoother. |
| **Iterations** | 1 to 30 | 4 | How many blend passes run. More passes give a softer result. |
| **Smooth radius** | 0 to 24 | 3 | How many vertex steps out from a hard edge may change. Bigger spreads the blend wider. |
| **Blend (lambda)** | 0 to 1 | 0.5 | How strongly each pass pulls a vertex toward its neighbours. |
| **Auto-run on avatar load** | on / off | on | Smooth new avatar meshes by itself. |
| **Protect non-manifold edges** | on / off | on | Leave vertices on edges shared by 3 or more triangles alone. |
| **Only smooth selected meshes** | on / off | off | Smooth only the meshes ticked in the list below it. |

### Choosing meshes

The list shows every skinned mesh in the scene that uses at least 2 bones, sorted by name. Click
a row to tick or untick it. **Select All** and **Select None** do what they say, and **Rescan**
refreshes the list after you load a different avatar (it also refreshes every time you open the
window). The ticks only matter while **Only smooth selected meshes** is on.

### Smooth Now and Reset

- **Smooth Now** smooths every mesh it is allowed to (all of them, or only the ticked ones) right
  away with the current settings. It also works on meshes that were smoothed before, so pressing
  it twice smooths twice.
- **Reset** forgets which meshes were already smoothed, so auto-run treats them all as new again:
  with auto-run on, they get smoothed once more, on top, within about a second. It does **not**
  undo smoothing. To get the original weights back, reload your avatar.

Want to compare settings fairly? Turn **Auto-run** off, reload your avatar (original weights),
change the sliders, then press **Smooth Now** once.

### Status messages

- *No choppy boundaries found; nothing to smooth.* The mesh has no hard edges at the current
  threshold. Try a lower **Boundary threshold** if you still see creases.
- *Mesh '...' is not CPU-readable; cannot smooth.* The mesh was built without Read/Write enabled.
- *No meshes selected: tick one or more in the list.* **Only smooth selected meshes** is on but
  nothing is ticked.

## Updates

The plugin checks GitHub for a newer release at most every 6 hours (the answer is remembered
between launches). When there is one, a green **Update vX** button appears at the top of the
window, next to the X. Click it and choose **Install update**: the plugin downloads the new zip,
checks it, and finishes the install when you close VNyan (Windows asks for permission once if VNyan
is in Program Files). Start VNyan again and you are on the new version. **What's new** opens the
release page, and running `install.bat` from the zip by hand still works. The plugin stays quiet
when you're offline.

## Troubleshooting

- **No Bone Weight Smoother button in the Plugins window:** turn on **Settings > Misc > Allow
  Third Party Plugins** in VNyan. When it's off, VNyan loads no plugins at all.
- **Several VNyan copies on one PC:** make sure you installed into the copy you actually start.
  The installer lists every VNyan it finds so you can pick.

## Building from source

You need Windows, VNyan, and **Unity 2022.3.22f1** installed through Unity Hub (it builds the
`.vnobj` and provides the C# compiler).

```
build_vnobj.bat "<your VNyan folder>"
```

Without the argument it uses the `VNYAN` environment variable, or finds VNyan the same way the
installer does. Set `UNITY` to a `Unity.exe` path to use a different editor. It:

1. compiles `VNyanBoneWeightSmoother.dll` against your VNyan's own DLLs (`VNyan_Data\Managed`),
2. builds `BoneWeightSmoother.vnobj` with Unity in batch mode,
3. copies both into `dist\`.

Then run `install.bat` from the repo folder: it installs straight from `dist\`.
`python make_release_zip.py` packs the release zip.

| Path | What it is |
|---|---|
| `BoneWeightSmoother.cs` | the smoothing itself (plain Unity code, no VNyan dependency) |
| `BoneWeightSmootherWindow.cs` | the VNyan plugin: window, settings, auto-run, mesh list |
| `PluginChrome.cs` | the X close button and the one-click update |
| `WindowDrag.cs` | dragging the window |
| `_unitybuild/` | the Unity project that builds the window into the `.vnobj` (`Assets/Editor/BoneSmootherBuild.cs`) |
| `dist/` | the prebuilt plugin files |

## Credits

VNyan and its plugin interface are made by Suvidriel.

## License

MIT. See [LICENSE](LICENSE).
