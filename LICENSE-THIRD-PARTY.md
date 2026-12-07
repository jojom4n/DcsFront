# DcsFront – third-party software and licenses

DcsFront itself is licensed under the GNU GPL 3.0 (see `LICENSE`). This file lists the
third-party software **bundled with** or **consumed at runtime by** DcsFront.

## Bundled

### MapLibre GL JS 6.19.0 — BSD-3-Clause

Bundled in `web/vendor/maplibre/` (version pinned in `web/vendor/maplibre/VERSION.txt`,
source: <https://github.com/maplibre/maplibre-gl-js>). Used by the web client to render
the map basemap on the GPU.

Full license text: [`web/vendor/maplibre/LICENSE`](web/vendor/maplibre/LICENSE).
Summary: Copyright (c) 2023, MapLibre contributors — permissive BSD-3-Clause license,
compatible with the app's GPL-3.0.

The bundled package also contains code from upstream projects, each under its own
permissive license, all covered by the same file:

- mapbox-gl-js v1.13 and earlier — BSD-3-Clause, Copyright (c) 2020, Mapbox
- glfx.js — MIT-style, Copyright (C) 2011 by Evan Wallace
- a portion of d3-color — BSD-3-Clause, Copyright 2010–2016 Mike Bostock

## Consumed at runtime (not bundled)

### Esri World Imagery — online map tiles

The "Satellite" basemap loads map tiles from Esri's ArcGIS Online service
(<https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}>)
only when the user selects it and the machine has network access. Without network the
client falls back to the local DCS-generated basemaps; no tile is stored on disk.

Imagery is used with attribution, as required by the service. Attribution string shown
in the app (map corner, "Satellite" basemap only): **© Esri, Maxar, Earthstar Geographics**.
Service copyright text (service metadata, `f=json`): *"Source: Esri, Vantor, Earthstar
Geographics, and the GIS User Community"*. Esri and its data providers are not affiliated
with DcsFront.
