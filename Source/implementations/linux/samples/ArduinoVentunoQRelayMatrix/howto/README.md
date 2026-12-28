# VENTUNO Q relay matrix how-to pages

Static HTML pages that walk a newish IoT developer through the Arduino VENTUNO Q Qwiic relay + LED matrix sample from architecture to deployment and debugging.

Open [`index.html`](index.html) in a browser. No build step is required and the pages are fully self-contained: CSS, JavaScript, and the IBM Plex font files are bundled under `assets/` for offline use, with system-font fallbacks.

## Pages

- [`index.html`](index.html) - overview, the three key ideas, digit frame previews, and links to the other pages.
- [`how-it-works.html`](how-it-works.html) - MPU/MCU ownership split, router/socket/companion data path, Qwiic I2C relay register map and driver API, MessagePack-RPC envelope, digit frame packing, driver/core assembly binding, and validation rules.
- [`deploy.html`](deploy.html) - prerequisites, the one-command PowerShell deploy flow, script options, step-by-step behavior, progress messages, verification, and manual commands.
- [`debugging.html`](debugging.html) - symptom table, layer-by-layer checks, assembly-loading and Qwiic relay debugging, matrix-specific debugging, exception/error-code map, and compile/flash troubleshooting.
- [`reference.html`](reference.html) - printable quick reference for paths, relay bus/driver/registers, RPC methods, error codes, digit frame bytes, environment variables, script defaults, and the container runtime recipe.

## Assets

- `assets/site.css` - shared responsive styles, including the dark-blue/azure/pear/orange palette, card layout, step list, diagram layers, and printable styling.
- `assets/site.js` - renders packed 13-byte matrix frames into 104-cell LED previews from each `.led-grid[data-frame]` element and wires up copy buttons for code blocks.
- `assets/fonts/` - local IBM Plex Sans, Serif, and Mono WOFF2 files (Latin subsets), with the SIL Open Font License in `OFL.txt`.

## Design notes

The visual language takes cues from the Wilderness Labs palette and layout conventions (deep navy `#053659`, azure `#23abe3`, pear `#c9db31`, orange `#ef7d3b`, IBM Plex web fonts, card/hero/section structure) without copying proprietary logos, illustrations, or site code. The brand mark and all page content are original to this repository's sample documentation.
