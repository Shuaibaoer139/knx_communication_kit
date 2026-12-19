# Product profiles

Each KNX product has its own ETS Group Address XML.

1. Export the group addresses from the product's ETS project as XML.
2. Save the XML in this folder.
3. Set `groupMap` in `runtime.config.json` to that file.
4. Add the product and tool individual addresses to `deviceNames`.

The monitor reads `GroupAddress`, `Address`, `Description` and `DPTs`. The CO number and
function name are extracted from the description, while the DPT is normalized from the
ETS `DPST-*` value.
