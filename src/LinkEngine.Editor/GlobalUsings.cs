// The editor is built on the Trellis UI framework: Foundation (primitives/painter/backend contracts/icons), Trellis
// (runtime, widgets, layout, controls, overlays), the Workspace dock module, the TrueType text provider and the
// OpenGL backend.
global using System.Numerics;
global using LinkEngine.UI.Foundation;
global using LinkEngine.UI.Trellis;
global using LinkEngine.UI.Trellis.Workspace;
global using LinkEngine.UI.Text;
global using LinkEngine.UI.OpenGL;
global using RectF = LinkEngine.UI.Foundation.UiRect;
global using UiColor = LinkEngine.UI.Foundation.UiColor;
// Disambiguate Trellis controls from the System.Windows.Forms types that WinForms projects import implicitly.
global using Button = LinkEngine.UI.Trellis.Button;
global using Label = LinkEngine.UI.Trellis.Label;
global using Checkbox = LinkEngine.UI.Trellis.Checkbox;
global using Panel = LinkEngine.UI.Trellis.Panel;
global using Control = LinkEngine.UI.Trellis.Widget;
global using Application = System.Windows.Forms.Application;
