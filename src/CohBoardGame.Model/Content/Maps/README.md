# Map files

Every map of the game, the printed ones included (Across the Don, Moro River, Trois Ponts). Maps are made with the
viewer's map editor (*Map editor* under *Play* in a debug build, or `/?map-editor`). Put the downloaded `.json` file in
this folder: it is built into the model and the map is in `Maps.All`, so it shows on the
setup screen, plays in the arena, and saved games on it load. A file that is not a playable map, or whose id is
already taken, is left out (`Maps.FileProblems` says why; the tests fail on it).
