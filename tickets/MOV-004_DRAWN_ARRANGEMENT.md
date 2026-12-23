# MOV-004 — Drawn destination arrangements

**Status:** Pending (future gameplay ticket)

**Dependencies:** Shared group movement and clearance-safe settlement, selection and move-command input.

## Objective

Allow the player to hold the right mouse button and draw a line or arbitrary curve defining the final arrangement of selected units.

## Requirements

- Distinguish an ordinary right-click from a right-click-and-drag gesture.
- Capture and preview the drawn ground-space path.
- Allocate individual destination positions along the drawn path using its arc length and selected unit count. Long paths produce wider spacing and short paths produce tighter spacing, subject to the participating units' physical clearance.
- Resolve each destination against map bounds, traversability, unit clearance and reachable connectivity. If the drawing cannot accommodate the selected units safely, expose that constraint in the preview and handle invalid positions explicitly.
- Submit an authoritative explicit-arrangement movement order using the existing ownership validation and navigation request lifecycle.
- Each unit independently navigates toward its assigned final position using shared navigation policies where compatible, local fields and terminal navigation. The drawn path represents the final arrangement, not a series of route waypoints.
- Preserve ordinary right-click movement toward a common destination area with natural settlement.

## Acceptance criteria

- Straight and curved drags produce the corresponding final arrangements.
- Spacing responds to drawn length and unit count without violating physical clearance.
- Obstacles are navigated using the actual navigation system; blocked or insufficient-clearance positions are handled safely.
- A normal right-click continues to converge toward one shared destination.
- The player sees a destination preview before committing the drag command.

## Out of scope

Route drawing, formations preserved during travel, tactical formation behaviors, networking and implementation in the current movement correction.
