# R3E Tool

Opens RaceRoom Racing Experience archives (`.kluns.public` and `.kluns`) and exports textures and 3D models.
It only reads the game folder and refuses to export into it. No installation; needs 64-bit Windows 10 or 11.

## The window: R3E Tool.exe

1. The game is found through Steam. If not, press **Change...** and pick the `raceroom racing experience` folder.
2. Search (for example `tracks interlagos`) and click a name. It opens in a tab of its own. Close a tab with its **x**,
   the middle mouse button or Ctrl+W.
3. Click a model or a texture in the tab to see it. The model shows small textures after a few seconds and sharpens them
   while you look at it; the first time this can take up to about 80 seconds.
4. Tick the formats you want. The tool remembers them.
5. Export:
   - **Export everything in this tab**: all models (every LOD) and all textures of the open tab.
   - Tick boxes on the left, then **Export ... ticked**: everything that is ticked. Ticking a folder ticks everything in it.
     While something is ticked, the button exports the ticked files and not the open tab; **Clear ticks** removes all ticks.
   - **Only ...** (the button shows the name): just the models or textures you selected in the tab, and the pictures they need.
     For a car model it exports all of its LODs.

The button at the top right switches between the **dark** and the **light theme**. The tool remembers it.

Only the three tabs you used last stay in memory. An older tab reads its file again when you go back to it.

For a car, open cars > car_models > (maker) > (car) > car_template and pick a **Livery** above the lists.
The first export of a car takes about one to two minutes, because its textures have to be rebuilt. The tool works
in the background with low priority and little memory, so it is not fast the first time. The rebuilt textures are kept in
`%TEMP%\R3E Tool` (3 GB at most), so the next export takes a few seconds. You can delete that folder at any time.

**Tracks:** one track is split over several files in the game. `avus` is the main file, `avus_98` holds only what is different
in that layout, and `avus_event_...` holds the banners. When you open a main file or a layout, the tool loads the files that
belong together and shows the whole track as the first model, `..._complete`. The line below the picture says which files were used.

Very large tracks can take up to a minute to open and need about 2 GB of free memory.

## Command line: r3e.exe

    r3e list interlagos
    r3e info interlagos
    r3e export interlagos -o D:\R3E-Export
    r3e export "norisring*" -o D:\R3E-Export --dds --fbx
    r3e info renault_cliocup\car_template
    r3e export renault_cliocup\car_template --skin 11 -o D:\R3E-Export --obj --png
    r3e export renault_cliocup\car_template -o D:\R3E-Export --fbx --no-pictures
    r3e unpack interlagos -o D:\R3E-Export

## What you get

- `textures\` PNG and/or the original DDS. Normal maps are saved as ordinary RGB normal maps in PNG.
- FBX (best for 3ds Max, also Blender), GLB (Blender, File > Import > glTF 2.0) and/or OBJ models next to the `textures`
  folder. Keep the models and the `textures` folder together, because the models link to the images.
- FBX keeps every part as an object with its own name and pivot, in metres, with the smooth shading of the game.
  For OBJ in 3ds Max: turn "Import normals" on and leave smoothing groups off.
- `..._opacity.png` is the transparency of glass and other see-through pictures. `..._glow.png` is made for flames and
  lamp glow: the game adds these as light, so black had to become transparent. The flame pictures hold 32 moments one
  below the other; the strongest one is moved to the top, because that is the part the model shows.
- `..._shine.png` shows where a part is shiny. `materials.txt` lists every material and the pictures that belong to it.
- Cars: `_LOD0` is the full car, `_LOD1` and `_LOD2` are simpler versions for distance, `_effects` holds flames and
  spinning-wheel discs, and the driver is a model of its own. Each livery gets its own folder.
- The driver, steering wheel and gear stick stand where the game puts them: they are posed with the skeleton in the game file,
  hands on the wheel and the wheel straight. Import the car or cockpit and the driver together and they fit.
- 12 cars (for example renault_lagunasupertouring1998 and opel_vectrasupertouring1998) have several sets of wheels; the others
  are models of their own, `_wheels_1_LOD0` and so on. The game files do not say which livery uses which set, but every livery
  brings a picture for one rim only, and on any other rim that picture falls apart into stripes. The tool measures which rim the
  picture was drawn for (the outlines of the rim's texture map lie on the edges drawn in its own picture) and the car shows that
  set. This fixes the wheels of the Honda Accord, Audi A4, BMW 320 E90, Mercedes 190E, Seat Leon WTCC and Opel Vectra.
  The Alpine A110 Cup carries the rim of the A110 GT4, while its liveries bring a picture for another rim; it gets the GT4's
  wheel picture. The log says what was done (`Wheels: ...`).
- A wheel that lost triangles in the file is shown as the same wheel from the other end of the car when that one is whole.
- Window nets are made of thin straps. Where the file is damaged, wide flat sheets stand across the net (Citroen C-Elysee,
  Audi R8 LMS and others); they are left out. Real wide straps and belts are rectangles and stay.
- A few livery pictures lost so much in the file that they cannot be put back exactly (Koenigsegg CCGT livery gt1_6).
  The parts that do not fit are filled from the smaller copy inside the picture: soft, but without coloured noise.
- Window pictures of liveries (for example the Audi RS3 TCR windscreen with name and number) are mapped as in the game; the
  dark tint comes from the livery's own see-through picture.
- `contents.txt` everything in the archive, with original paths.
- Tracks: `..._complete` is the whole track. The main file also has `lod_1` and `lod_2`, the versions the game uses for other
  detail levels.

## Limits

- **Car and livery files have data missing inside the game files.** The tool rebuilds it, so the result is very close
  but not always identical to the original:
  - Textures: a few small blocks can be wrong. `contents.txt` marks the doubtful ones "visible errors possible".
  - Meshes: missing points and triangles are found from the open edges around the hole and from equal parts (other
    wheels, the other side of the car, other detail levels). Many shapes are stored in several car files; then the undamaged
    copy is used. A few small faces can still be wrong or missing.
  - After the repair every damaged part is checked: triangles that are stretched far beyond their neighbours, or that lie
    across the surface direction stored in their own points, were joined to wrong points and are left out (`contents.txt`
    says "stretched triangles left out"). When a file holds the same shape twice (for example the rear wing of
    raceroom_fr1x22), the copy that came out clean is used for both.
  - Many parts list their triangles in the order of their points (squares of four points one after another). When
    the game file lost such triangles but kept their points, they are put back in that order (`contents.txt`: "triangles
    put back between kept points"). A rebuilt triangle is kept only when it is as short as the part's own triangles,
    faces the way its points do and lies next to the rest of the part. This brings back most of the
    porsche_caymangt4mr dashboard (air vents, gauges, switches), much of the mclaren_570sgt4 seat, the left wiper of
    the Hyundai i30 and the cage of audi r8_ultra. Points that the game file lost as well cannot come back: some seats
    (mclaren_570sgt4 back, hyundai_elantrantcr2021) still have holes.
  - A part the game file damaged beyond reading is made again from its partner with the same points and triangles
    (`contents.txt`: "lost in the game file, made again as the mirror image of ..."), but only when the mirrored (or
    equal) partner fits exactly the bounding ball the file still keeps for the lost part. This brings back the right
    inner mirror of both Hyundai i30 cars, mercedes_amgcdtm1995 and audi_rs_5_dtm, and the splitter of
    bentley_continentalgt3. Parts with no such partner stay out (nissan_300zx dial glass, one hyundai_elantrantcr2021
    seat piece, the mercedes sls inner mirror).
  - In a very deep output folder, texture names that would make a path of 260 characters or more (the Windows limit)
    are shortened to their start plus a short code; the models and `materials.txt` use the shortened names.
  - Wipers are repaired from their shadow copy in the cockpit file. That copy can be stored at another size (left
    wiper of mclaren_570sgt4) and is then scaled back. When the copy has a part in another pose and would pull the
    wiper apart (peugeot_406st1998, porsche_963, cougar_c14-1, alfaromeo_156supertouring, volvo_850supertouring),
    it is not used and the wiper's own repair is kept.
  - Some parts are too damaged to fix fully, for example the seat of porsche_911rsr2019 and parts of the
    raceroom_fr90 cockpit; they can still show spikes.
  - Some bodies have a small hole on one side in the game itself (for example ford_mustang_imsa_gto). It is closed like the other side.
  - Black liveries are the hardest case, because black is what is missing: a few small spots can be in the wrong place.
- Some parts have no picture in the game, only a paint colour (for example the body of the Cupra Formentor safety car).
  They are exported plain. Bodies with no picture of their own (for example vw_id_r) get the livery.
- Some liveries sit in a folder with another name than the car (for example zakspeed_capri, pagani_zonda_r,
  saleen_s7r, seat_leontcr2019); the tool knows these pairs.
- Mirror glass with no picture gets the game's mirror tint picture instead of white.
  - When a large piece of a part is missing, the complete version of the next detail level is used instead (about ten
    parts in all cars, for example the body of porsche_911rsr2019). `contents.txt` says where.
- 18 cockpits (for example peugeot_406st1998, ferrari_296gt3, astonmartin_vantagegt32024) have much more data missing than
  the others. Their textures are rebuilt too, but some are blurred or streaky, most of all the main interior pictures of
  lamborghini_temerariogt3 and astonmartin_vantagegt32024.
- About 90 small textures in the whole game cannot be read (mostly reflection pictures of dials). They are skipped.
- In 7 tracks (adria2003, chang, falkenberg, infineon_raceway, knutstorp, moscow_raceway_dtm, twinforest) some objects
  cannot be matched to their place. They are exported to `meshes_without_placement` instead of being guessed.
- `.jca` files (sounds, menu backgrounds) are encrypted and not supported.
- Some advertising boards and flags on tracks have no picture: the game puts the adverts on them while it runs.
- Ground that blends several textures gets one of them, grass when there is one.
- Export only. Nothing can be put back into the game.
- Some game files hold points that are empty (zero or almost zero). Triangles that use them are left out;
  the note says "triangles of empty points left out". Small loose pieces made by the repair are left out too.
- When a part is broken and its twin on the other side is whole and the same, the part is made again
  from the twin ("made again from the equal part"). A broken wing is closed with its other half.
- Lamp glass that lost most of itself: when the lamp on the other side is whole, the glass is made again as its
  mirror image (Skyline 2000RS rear lamp, Audi R18 headlight). When both lamps are broken (Skyline 2000RS
  headlights), the glass is closed again as one smooth cover over the good points of both lamps ("glass closed
  again over its good points"). Its shape is then simpler than the original.
- Glass and small parts such as gauge needles often store point directions that lean far away from their surface
  (the game bends them for its reflections). These get directions that follow the surface, so they do not show
  patchy dark shading in 3D programs ("point directions set to follow the surface", 131 car parts).
- Glass with no picture (car with no livery) is shown as see-through tinted glass in the viewer.
- After a gap, the points of a part can come out a few places off, so all triangles behind it join wrong
  points (spikes, torn seats). The tool finds such stretches by the stored point directions and joins the
  triangles to the right points again ("triangles joined to their right points again"). 282 car parts had this.
- Behind a gap, big wrong sheets are now found and left out: triangles far larger than the sound triangles of
  the same part, triangles much wider than the part's thin tubes (roll cages), and long triangles that lie at an
  angle to their own points. Each rule was checked against all car files so that sound parts stay unchanged.
  Nissan Skyline GT-R R32 and Skyline 2000RS cockpits were the worst; a few small dark pieces are still left
  in the R32 dashboard.
- A part whose gaps add up only a few bytes wrong is kept now, if keeping just its certain part fails;
  the end of its triangle list is checked like a gap.
- Tracks: all 616 track files were checked; no track mesh is damaged.
- 32 small car parts (mostly inside mirrors, shadow meshes and dial glass) are still left out: too much
  of them is missing in the game file.

Game content belongs to its owners; check the game's terms before you share exported files.

The order of the pictures inside a livery was learned from R3E Tool by GM25.

## Changes in this build (fixes for 406, Nissan and lamp glass)

- **Regression fixed (406 cockpit, also GT-R GT1 seat):** the newest version only re-joined torn triangles that lie
  behind the first damaged point. In some parts that point is found too late (the 406 inner mirror holder: point 5035 of 5038),
  so 585 shifted triangles were left as spikes across the mirror. A stretch in front of that point is now re-joined too,
  but only when moving it makes at least 95 % of its triangles fit and the shift is small (16 points or less), so wheels
  and symmetric panels (the 406 hood and tyres that the older build damaged) stay untouched.
- **Nissan Silvia front:** splitter_ashape (the whole front body) lost 350 triangles (6 %) and came out with broken fenders.
  Parts that lose 300 or more triangles and at least 4 % now take the complete version of the next detail level.
- **Lamp glass:** a lamp glass that lost triangles while the same glass on the other side is whole (same points and
  triangles in the file) is made again as its mirror image (R90CK left headlight, 406, GT-R GT1/GT3, Skyline R32).
  Glass closed again over its good points (Skyline 2000RS headlights) is laid onto one plane, so it has no folds.
- **Start error fixed:** a build made with a newer compiler against newer .NET showed
  `Method not found: 'System.String[] System.String.Split(Char, System.StringSplitOptions)'` (Polish Windows:
  "Nie odnaleziono metody") and stopped. That method exists only in .NET Core / .NET 5+, not in the .NET Framework 4
  that the tool runs on. The programs are now built with `build.cmd` again, so they only use what Windows has.

## Building

Run `build.cmd`. It uses the C# compiler that is part of Windows (.NET Framework 4,
`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`). Source code is in `src`.

Do not build with `dotnet build`, a .NET Core / .NET 5+ SDK or other reference assemblies: the program may then call methods
that .NET Framework 4 does not have (for example `string.Split(char, StringSplitOptions)`) and stop at start with
"Method not found". In code, split with an array: `s.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)`.
