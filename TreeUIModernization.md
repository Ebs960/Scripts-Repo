# Technology and Culture UI Modernization

This guide includes the panoramic modernization and the full-screen shell/hover-popup integration. The runtime trees contain only a compact progress header, murals, connection lines, icon/name nodes, and a floating details popup. No navigation controls are created.

## Custom Artwork Assignments

The remote `feature/tech-culture-hover-popups` branch and draft PR #545 were checked. The local shared popup/model already improves on that draft by computing details without permanent labels and scrolling rather than truncating them. Existing helpers are reused; no new C# scripts or dependencies were added in this integration.

Both campaign prefabs now reference the four supplied blue/gold sprites. The older parchment node and progress artwork is not used by the modern tree presentation:

| Controller Field | Required Sprite | Shared Component Destination |
| --- | --- | --- |
| `mainShellSprite` | Tech/Culture Main Shell, transparent center | `TreePanelView.mainShellSprite` |
| `nodeButtonSprite` | Tech/Culture Node Button, no baked labels/icons | `TreeNodeVisual.backgroundSprite` on existing runtime nodes |
| `researchProgressSprite` | Research Progress Bar Background, blue/gold channel | `TreePanelView.researchProgressSprite` |
| `hoverPopupSprite` | Technology/Culture Hover Popup Background, title and divider | `ResearchHoverPopup.backgroundSprite` |

The shared shell uses nine-slice borders measured from its transparent opening. This keeps the viewport inside the frame without letterboxing the shell at ultrawide or 4:3 aspect ratios. Missing shell art leaves the center transparent; missing node/progress/popup art uses plain functional blue UI.

Import all four as **Sprite (2D and UI)**, Single, **Full Rect**, with alpha transparency enabled and sufficient texture resolution. Preserve alpha in the source files; do not flatten the shell's transparent opening. Keep the existing Canvas/CanvasScaler settings. In Sprite Editor, measure borders from the artwork rather than guessing pixel values:

- Main shell: protect the corner/frame strips and include the WHOLE header band in the top border. The transparent central region is the sliced center. A sliced shell fills its parent; an unsliced shell is aspect-fitted with the viewport inset to its actual visible opening.
- Node: the existing blue/gold node PNG is trimmed to its frame and nine-sliced (48-pixel borders, 400 pixels/unit), so only the interior stretches. Node hit areas and visible frames are 220 x 110; labels wrap and autosize inside the frame, with a separate 64-unit icon slot.
- Progress: protect the thin decorative frame. The fill lives in a separate clipped inner channel, never on top of the frame. `TreePanelView.progressChannelInsets` is normalized left/bottom/right/top padding; sliced borders and unsliced aspect fitting are also respected. Adjust these values if the painted channel has extra interior padding.
- Popup: protect the corners and include the WHOLE title band AND divider in its top border. `titleSectionHeight` can reserve additional room. Unsliced artwork uses a fixed aspect-correct popup size; its text is inset to the painted frame with `unslicedContentInsets` (left, bottom, right, title-band top) and the body starts at `unslicedTitleFraction`. Body content always scrolls below the title/divider.

Do not add permanent node progress bars, costs, turn labels, descriptions or unlock lists. Runtime nodes retain the existing background, icon, name and Button. Queue commands remain functional; legacy queue badges are hidden in modern presentation.

## Changed Scripts

Full-screen/hover-popup follow-up:
- `TechUI.cs`, `CultureUI.cs`: four explicit artwork slots, live header observations, player-civilization switching, separate unit-unlock details, legacy panel hiding, and existing popup lifecycle. Gameplay selection, prerequisite and Shift-queue methods are unchanged.
- `TechButtonUI.cs`, `CultureButtonUI.cs`: assign shared node art, retain pointer/selection/click handlers, and hide legacy queue badges in modern presentation.
- `TreePanelView.cs`: responsive native header, clipped normalized progress channel, artwork-aware shell/viewport layout, transparent non-raycasting decoration, legacy material removal, no generated navigation UI, and retained serialized fields.
- `TreeNodeVisual.cs`: one universal sprite, subdued locked/completed tints, restrained active/selected outlines, and separate icon/name regions.
- `ResearchPopupInfo.cs`: existing data model now exposes a separate optional Units section.
- `ResearchHoverPopup.cs`: existing shared popup now respects the sprite's slice borders/title band or unsliced aspect ratio, without recoloring supplied art or adding an extra artwork border.
- `Tech/Technology UI.prefab`, `Culture/Culture UI.prefab`: additive `legacyInformationPanels` references hide `Technology Title` and `Cultural Development` on Show. Existing object IDs, sprite GUIDs, controller references, content, layouts and close buttons are retained.
- The campaign art update adds import metadata for the supplied murals and wires the four skin sprites. It adds no scripts, components, or packages.

Original panorama modernization:

Modified:
- `TechTreeBackgroundData.cs`, `CultureTreeBackgroundData.cs`: authoritative continuous multi-age mural segments.
- `TechUI.cs`, `CultureUI.cs`: shared background rendering, final union bounds, navigation, optional shared shell, progress/actions, defensive references, right-click inspection entry points, rebuild controls.
- `TechTreeBuilder.cs`, `CultureTreeBuilder.cs`: shared panoramas and bounds after editing. Culture layout loading also fixes an existing conditional brace/load-path defect.
- `TechButtonUI.cs`, `CultureButtonUI.cs`: shared node styling and right-click inspection, retaining existing left-click actions, eligibility, queue badges and tooltips.
- `TechPaletteItem.cs`, `CulturePaletteItem.cs`: convert pointer coordinates into the original layout coordinate system after content padding is added.

Created:
- `TreePanorama.cs`: serializable segments, resolved sprite rectangles, age-range lookup and shared rendering without era labels.
- `TreeContentBounds.cs`: final padded union bounds and stable layout-coordinate conversion.
- `TreeNavigation.cs`: cursor-centered wheel zoom, normal ScrollRect panning, middle-button pan, reset and focus.
- `TreeNodeVisual.cs`: common locked/available/active/completed surfaces and independent selected outline; optional state sprites.
- `TreePanelView.cs`: shared configurable shell layout, dark surfaces, header progress and control binding, now extended as described above.
- Corresponding C# `.meta` files and this guide.

Research catalogs, gameplay data, TreeLayoutData formats, murals and saved JSON positions are unchanged. The campaign repair additionally fixes the actual viewport anchors/RectMask2D and routes panel visibility and Escape through UIManager. Existing object IDs, artwork GUIDs and controller references are retained.

## Panorama Architecture

Both background assets expose authoritative `segments`. Each entry has a sprite, inclusive `startAge`/`endAge`, and an unscaled `displayWidth`. Per-age image configuration and fallback have been retired; missing panoramas log an error without preventing node creation. Segments are sorted by starting age, not rendered once for every age. One mural can span multiple ages.

With `displayWidth = 0`, width is calculated from `displayHeight` and the sprite's actual rect aspect ratio. All such murals share the same displayed height and global `backgroundScale`. Explicit widths are respected and height is derived from that width and the actual aspect ratio. No cropping, stretching, or letterboxing within adjacent image rectangles is introduced. Segments are top-aligned. For different sprite ratios and a common height, leave widths at zero, or set each width to `displayHeight * sprite.rect.width / sprite.rect.height`. Arbitrary independent widths necessarily produce different heights when aspect ratios differ; identical heights AND arbitrary widths cannot both preserve entire images without cropping or distortion.

Segments are consecutive with no spacing or trailing spacer. Their heights are aspect-correct. Era markers are not rendered.

Age lookups divide a multi-age segment into equal chronological slots for grid fallback and optional age navigation. This never relocates nodes loaded from JSON. Use ascending, non-overlapping age ranges that cover the intended timeline; missing historical ranges have no independent image or reserved chronological slot.

The campaign prefabs save a `Tree Panorama` Image under the scroll content. A one-segment rebuild reuses it and applies the configured placement, without creating a second background. The renderer still creates `BackgroundContainer` for builder previews and multiple segments. Backgrounds do not receive raycasts; they pan and zoom with the nodes.

## Active Campaign Murals

Both trees use tiled murals described by a layout JSON (`tileLayout` on the background asset): Tech is 51,880 x 1360 in 13 tiles, Culture is 46,600 x 1360 in 12 tiles. Culture tiles are encoded at 2048 x 512 but displayed at the JSON's `width` x `height`; `textureWidth`/`textureHeight` give the encoded size. Every age has its own entry in `ageRegions`. Old artwork files are retained but unused.

Saved nodes retain their authored positions. Each background asset's `ageRegions` list maps age ranges to normalized mural sections (0-1 of the mural width), matching the painted era transitions: Paleolithic-Neolithic, Copper-Bronze, Iron, Classical, Feudal-Castle, Renaissance-Colonial, Enlightenment, Steam, Gilded, Modern-Information, and Nano-Galactic. Age-based fallback placement and age navigation use these regions, then fall back to equal-width age slots. Era markers remain disabled.

Ages: Dark Age was removed (its techs/cultures moved to Classical and Feudal) and Imperial Age was renamed Gilded Age. `TechAge` values are explicit and must never be renumbered, because assets serialize the numeric value; use `TechAges.Next/CountInRange/IndexInRange` to step over the unused value 6.

## Generating Tree Layouts

Use **Tools > Research Trees > Generate Tech And Culture Layouts** to rewrite `TechTreeLayout.json` and `CultureTreeLayout.json` from the research database. `Editor/TreeLayoutSolver.cs` places each item inside its age region, orders columns by prerequisite depth (a prerequisite is never placed to the right of its dependent), orders nodes vertically toward their prerequisites, and spreads each column over the full mural height. The console report lists any warnings, for example sections whose prerequisite chains are deeper than their available columns and therefore share a column. Nodes are 220 x 110. Rerun the generator after adding research or moving region boundaries; hand edits in the JSON are overwritten.

**Tools > Research Trees > Sync Research Database From Project** refills the research database with every TechData/CultureData asset in the project. Leave `allTechs`/`allCultures` on `Tech_Culture_Improvements.prefab` empty so the managers load the full database.

## Inspector and Prefab Setup

The campaign prefabs save the shell, header, progress bar, close button, and panorama. Their controllers bind the authored `TreePanelView`; the old static headings and details start hidden. The floating hover popup is still created lazily on the root Canvas, and research nodes and progress values are populated at runtime. No builder-prefab changes or JSON migration are needed.

For each runtime panel:

1. Keep all existing controller references, including ScrollRect, content, button prefab, layout JSON, background data, selected-node fields, icon and close button. Ensure the ScrollRect's Content points to that controller's content. Do not put layout groups/ContentSizeFitter on the manually positioned tree content; the bounds helper disables those components on that content only.
2. Keep the existing ScrollRect, content, scrollbars and both pan axes. Controllers reuse or add TreeNavigation for cursor-centered wheel zoom and middle-button panning, without creating navigation buttons. The viewport uses RectMask2D with a raycastable opaque dark Image; transparent stencil masks are disabled. Saved positions are retained, and the first opening focuses current research or the earliest node.
3. Keep `useFloatingPopups` enabled on TechUI/CultureUI. Their legacy name/icon/description/cost/prerequisite/unlock/economic field objects are hidden on Show, not deleted. Detail generation no longer writes those fields in floating mode or changes their active state during RefreshUI. They remain available for compatibility if a project explicitly opts out of floating mode.
4. Add/assign `TreePanelView` on the panel root to configure its values before Play Mode. When unassigned, the controller creates/reuses the existing panel's shell component. Assign `panelShell` to the panel root and `treeViewport` to the WHOLE existing ScrollRect object, not its nested masked viewport. Keep this ScrollRect and the header as direct children of the shell so its layout helper can arrange them.
5. Enable `fullScreen`, `arrangeAssignedRegions` and `hidePermanentDetails`. The root stretches to its existing parent Canvas region; CanvasScaler is not replaced. Header layout is 52 units at wide sizes, 80 at widths below 900, and 112 below 480, enlarged if a sliced header band requires more room. Unsliced shells preserve aspect ratio. The viewport occupies the remaining opening, without a bottom/right information region. Disable arrangement only for an equivalent custom full-screen prefab layout.
6. Keep the old `selectedNodeArea` and `infoSurface` assignments if present; the shared view hides them. Populate `legacyInformationPanels` with any other opaque legacy detail/sidebar backgrounds and obsolete static title objects not covered by the controller's field references. The helper does not guess which unreferenced decorative siblings are safe to hide. Never assign the main shell, tree viewport or an ancestor containing the tree to this list.
7. Assign the four controller artwork slots. Optional component-level overrides are available on TreePanelView, TreeNodeVisual and ResearchHoverPopup. `surfaceSprite` and other previous fields remain serialized for compatibility, but the main shell uses `mainShellSprite`. Supplied art renders white-tinted with no extra shell frame; legacy shell materials are cleared.
8. For a prebuilt header, assign `titleText`, `focusText`, `researchProgress`, `progressBackgroundImage`, `progressFillImage`, `progressText`, and `turnsRemainingText`. Otherwise the view creates them. Use a separate FillChannel/RectMask2D below the background; directly assigned fills are wrapped automatically when necessary. The normalized fill is clamped accumulated progress/cost, with zero-cost and no-income handling. There is one header progress bar, not one per node.
9. Legacy `navigationGroup`, zoom/reset/focus controls and permanent selection/research controls are hidden in the default layout; no replacement navigation UI is introduced.
10. Assign the same existing close Button to the controller and view. It is moved into the header without changing its controller/UIManager click wiring, and uses the standard `UI/X Button.png` art. In the wide header the title, current focus, progress bar and turn estimate scale up to 32, 26 and 18 point text, and unsliced progress art keeps its aspect ratio. A missing close button is created and bound to Hide. Retain existing panel names and opening/closing integrations.

Suggested hierarchy (reuse objects where possible):

```text
Existing Canvas [existing CanvasScaler, GraphicRaycaster]
  Technology UI / Culture UI [existing controller]
    Technology List / Culture List [TreePanelView]
      Scroll View [existing ScrollRect]
        Viewport [RectMask2D, opaque dark raycastable Image]
          Content [existing murals, lines, icon/name nodes]
        Existing scrollbars
      ShellArtwork [shared shell Image, no raycasts, above viewport]
      Tree Header
        Title, Current Focus, Existing Close Button
        ResearchProgress
          ProgressBackground [Image]
            FillChannel [RectMask2D]
              ProgressFill [Image]
            ProgressLabel [TMP]
          TurnsRemainingLabel [TMP]
      Legacy Details / Static Heading [inactive; references retained]
  ResearchHoverPopup [dedicated host, outside tree zoom hierarchy]
    Floating Details [Image, CanvasGroup]
      Icon, Name, Age and Status
      Scrollable Details [ScrollRect, transparent Image, RectMask2D]
        Details [single TMP text, ScrollRect content]
```

## Shared Popup Setup

Quick runtime setup: leave `hoverPopup` blank on both controllers. On first hover, the controller finds/creates one ResearchHoverPopup under its root Canvas; both trees on that Canvas reuse it. Existing TechButtonUI/CultureButtonUI automatically connect pointer enter/exit and selection events. Do not add duplicate EventTrigger callbacks. A missing Canvas means the existing global tooltip remains the fallback; the regular tree panel requires its existing Canvas/EventSystem.

For a configurable shared prefab:

1. Create a dedicated RectTransform host under the existing root Canvas, add `ResearchHoverPopup`, and save it as a prefab. Leave view references blank to let it create its plain functional child view. Assign the SAME prefab asset or dedicated scene instance to both controllers' `hoverPopup` fields. Prefab assets are instantiated under the Canvas; scene hosts found under a zoom/content hierarchy are moved outside it. Do not put the component on a tree node or on a gameplay controller's own GameObject.
2. Keep the host enabled/active; the component handles its child view visibility. Put any background Image on the popup child, NOT a full-screen host Image that would intercept every click. The existing Canvas must have a GraphicRaycaster and the existing EventSystem/InputSystemUIInputModule must remain enabled. A CanvasGroup on the popup child controls visibility and raycasts.
3. Defaults are width 480 Canvas/UI units (including the transparent padding of unsliced artwork), height up to 70% of visible available area, show delay 0.15 seconds, hide delay 0.15 seconds, 12-unit node gap and 8-unit screen margin. Adjust `preferredWidth` (approximately 440-520), `maximumHeightFraction`, delays, colors, `font`, and optional `backgroundSprite` in the Inspector. No new art is required; it uses TMP's default font or an existing Canvas TMP font when unassigned.
4. If designing the child view yourself, assign `popupRect`, `backgroundImage`, `iconImage`, `nameText`, `summaryText`, `bodyText`, `detailsScroll`, and `popupGroup`. Use a compact header approximately 80 units high. Put bodyText as the sole scrolling content under the assigned detailsScroll viewport; the component owns its measured height. Use a RectMask2D and a transparent raycastable viewport Image. Do not attach layout groups or ContentSizeFitter that override the popup/content sizing. Optional ScrollRect scrollbar references can be assigned normally.
5. Body text stays wrapped at a readable fixed font size and is never shortened or auto-shrunk to fit a long unlock list. The popup height is capped and the body scrolls by wheel or drag. The pointer can move from the node into the popup during the short hide grace period to read/scroll. Configure your existing gamepad scroll bindings separately if needed; this update does not introduce a new global input map.
6. Blank description/unlock/yield/economic sections are omitted. Name/icon, historical age, status, cost, active progress, estimated turns, prerequisites, reverse-looked-up buildings/improvements/other unlocks, direct unlocks, yields, economic preview and legacy combat bonuses come from the controller's existing calculations. No duplicate technology/culture unlock scanner was added to the popup or tooltip system. The legacy economic preview formula is reused, not changed into a new economy mechanic.
7. Node corners are projected through screen space into the popup's Canvas, so tree zoom does not scale the popup. The layout flips beside an edge, tries above/below on narrow canvases, and clamps to available Canvas/safe-area bounds. Only one pending/visible research popup is active at a time. Ensure any separate popup Canvas uses appropriate sorting and a GraphicRaycaster; test camera/safe-area behavior in Unity.
8. Right-click inspection now pins the floating details using the previous info-only selection path. Keyboard/controller EventSystem node selection can also pin without starting research; disable `pinOnNavigationSelection` to opt out. Mouse selection events do not trigger that keyboard pin path. Escape, a new node hover/request, main-panel Hide/close/disable, and tree rebuild close or replace pinned content. A custom dismiss control can call `ResearchHoverPopup.HideImmediately()` or the controller's `ClosePopup()`.
9. `RefreshUI()` updates the header and visible popup. While a panel is open, lightweight observations detect active-item/progress/completion changes and player-civilization replacement; existing yield calculations refresh the header every 0.25 seconds. Unlock scanners are NOT run on every placement frame. The popup never invokes research/adoption actions.

## Scrolling and Selection

Campaign movement, selection, minimap repositioning and world labels are suppressed while either tree is open. UIManager restores campaign presentation without inventing a unit selection. Escape dismisses a pinned research popup before closing the tree; the same consumed-frame guard prevents pausing on that press. X, controller Hide, and panel switching all use centralized visibility restoration.

- Hover only builds information; it does not select/highlight a node or change research/adoption/queues. Locked/completed nodes still receive hover events despite the existing Button interaction eligibility.
- Left click retains the existing research/adoption and Shift-queue behavior. Locked/completed buttons retain their previous click eligibility and state handling. The popup is beside the node; if clamping overlaps the hovered node, its raycasts pass through that overlap to keep the node clickable.
- Right click pins inspection, including locked/completed nodes, without starting research. Existing public research/adoption methods remain available, but no new research/adoption mechanic or action is introduced by hovering or pinning.
- Left drag and existing scrollbars/wheel use the existing ScrollRect. Existing assigned pan components are retained; none are added.
- Wheel/drag over the popup scrolls its details. Retain existing EventSystem/InputSystemUIInputModule configuration and test overlay raycasts in Unity.
- No zoom, reset, focus, age-navigation, search or minimap controls are generated. Older serialized control references remain available but are hidden.
- During Play Mode, use the controller's **Rebuild Tree** context menu/public `RebuildTree()` after changing background/layout references; normal reopening retains the existing build-once cache and pan position. Re-entering Play Mode also rebuilds.

## Builder and Layout Compatibility

Assign the same respective background assets to the TechTreeBuilder and CultureTreeBuilder Inspector fields. No required builder hierarchy changes; they reuse their existing grid, palette, node prefabs, connections and buttons. Navigation is not auto-added to builders, avoiding changes to editor drag/input semantics.

Final bounds include the complete mural, actual node RectTransforms, rotated line rectangles, grid extents, optional label band and padding on every edge. Nodes extending left of x=0 or above y=0 are also included. Child anchors are adjusted to a shared padded layout origin while anchoredPosition values remain unchanged. Pointer-to-layout conversion uses that origin in both palette scripts, so padding is not saved into JSON. Repeated fitting does not accumulate padding. Keep new manually-created tree children aligned through `TreeContentBounds.AlignChild` if extending the builders further.

No JSON/layout migration or re-saving is required. Existing asset-name/display-name matching, node positions, prerequisite arrays, saved grid information, and public builder/controller methods remain available. New asset arrays are additive; neither TreeLayoutData script was changed. Existing builder grid snapping/occupancy and auto-layout limits are retained, not redesigned.

## Verification and Remaining Work

- Current full gameplay source compiled successfully using Unity 6000.4.9f1's actual Bee response file and compiler, with output redirected to temporary files. No Unity player build was performed.
- A temporary geometry harness executed the actual panorama/background/bounds source using lightweight Unity stand-ins. It checked five-versus-twenty segment rendering, exact adjoining bounds, custom widths and aspect ratios, multi-age coordinates, missing sprites, legacy fallback, union bounds beyond the mural, idempotent resizing and unchanged saved coordinates. It does not emulate Unity rendering, native RectTransform behavior in every configuration, raycasts or ScrollRect physics.
- Managed tests ran the compiled popup/model and shell math using actual Unity math structs. They cover both currencies' progress/turns, completion, zero income, omitted empty sections, unit details, 1000-entry unlock lists, edge/offscreen flips, header progress clamping and shell aspect fitting across 390x844, 844x390, 1280x720, 1920x1080 and 2560x1080. These do not invoke native gameplay, TMP rendering or EventSystem input.
- **No visual testing or Play Mode interaction testing was performed in Unity.** After assigning the actual sprites, verify both open/close paths, shared shell, active items, turn/progress updates, player switching, icon/name fit, all five node states, left click and Shift queues, hover delays, popup scrolling and edges, hidden legacy objects, murals, connection lines and both pan axes. Confirm no navigation controls appear and existing scene overrides reference the intended assets.
- Final art import/slicing/assignment and scene-instance testing remain Unity Editor work. No final artwork was fabricated and no unrelated parchment asset was substituted. Builders, layouts, JSON coordinates and gameplay systems were not changed in this integration.

### Required Unity Checks

| Check | Repository Verification | Still Requires Unity |
| --- | --- | --- |
| Technology hover information | Controller extraction inspected; shared code compiled | Hover actual technology assets; compare unlocks and economics |
| Culture hover information | Equivalent extraction compiled | Hover actual culture assets and age-gated entries |
| Locked prerequisites | Model text retention tested; controller requirements included | Disabled Button raycasts and actual prerequisite data |
| Active progress/turns | Compiled model arithmetic tested for both currencies | Turn refresh through existing managers/UI calls |
| Long lists | 1000-entry model output retained; scrolling code compiled | TMP sizing, wheel/drag/optional scrollbar behavior |
| Screen boundaries | Compiled flip/clamp math tested | Screen projection, CanvasScaler, cameras and safe areas |
| Hide on panel close | Hide, close-button, OnDisable, rebuild and owner cleanup inspected | Close/reopen, rapid switching and pinned lifecycle |
| Click interactions | Existing click/queue methods retained; hover model has no research calls | Left click, Shift queues, right click and keyboard/controller selection |
| Tree scrolling | Existing ScrollRect retained; no navigation UI generated | Both pan axes, popup scrolling and modal overlays |
| Layouts/gameplay intact | Editor/player slice compilation and existing panorama/layout geometry checks passed | Builder save/load/dragging plus in-game research/adoption progression |