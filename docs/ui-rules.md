# DcsFront — UI design rules

Decisions that live only in commits get re-litigated by the next branch. This file is the
single home for the standing UI rules; a change that contradicts one of them is a change to
this file first.

## Camera rule

The map camera obeys one rule, decided 2026-12-23 (plan v5 · B4). It ended a run of seven
commits in two days that each moved hover behaviour one way and back.

- **Hover highlights, never moves.** Pointing at a flight, package, target or threat
  highlights it on the map (its route draws at the selected weight). The camera stays put.
  This is the default and the reason the lists can be scanned without the map jumping
  around under the pointer.
- **Click / select frames.** Selecting a line in the Frag order, a flight symbol, an ATO
  timeline mark, a palette entry or a debrief event frames that route or target, with
  easing. The view it replaces is remembered.
- **Esc returns to the previous view.** After a framing, `Esc` eases the camera back to the
  view it had before the selection and releases the route-focus clamp (the lowered zoom
  floor a long route sets). `fit()` — entering the map, or the fit control — clears that
  memory: the whole front is the neutral view, and there is nothing to go back to.
- **Hover framing is opt-in.** `Layers → Chart → Hover frames route` restores the old
  behaviour (a hovered flight's full route is framed). It is off by default; the toggle
  exists for the players who preferred it, not as a second default.

Implementation: `web/js/map/layers.js` `frameHover`/`loadPreviews` gate the `focus()` call
on `lay.hoverFrames`; `web/js/map/map.js` `focus`/`center` store the prior view in
`camBefore` and `restoreCam()` (wired to `Esc` in `web/js/main.js`) eases back to it.