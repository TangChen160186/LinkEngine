// The editor consumes the Paper UI toolkit: Core (primitives/contracts/icons/text contracts), the Paper framework
// (elements, layout, widgets, overlays, dock workspace), the TrueType text provider and the OpenGL backend.
global using LinkEngine.UI.Core;
global using LinkEngine.UI.Paper;
global using LinkEngine.UI.Text;
global using LinkEngine.UI.OpenGL;

// Editor panels were written against the former RectF geometry type; it is an alias of the generic UiRect.
global using RectF = LinkEngine.UI.Core.UiRect;
