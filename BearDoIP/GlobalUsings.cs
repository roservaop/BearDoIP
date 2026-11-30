// WPF projects drop System.IO from the implicit usings (Path clash with System.Windows.Shapes.Path),
// so we add it back explicitly. Never import System.Windows.Shapes globally.
global using System.IO;
