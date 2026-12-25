# Third-Party Notices

RotoPad is built on .NET 10 (WPF / Windows Forms) and includes the following open-source NuGet packages:

## Microsoft.CodeAnalysis.CSharp.Scripting
- **Version**: 4.10.0
- **License**: MIT License
- **Copyright**: .NET Foundation and Contributors
- **Repository**: https://github.com/dotnet/roslyn
- **Usage**: Dynamic C# script and expression execution (`RunCSharp` / `RunCSharpExpr` modules).

## QRCoder
- **Version**: 1.8.0
- **License**: MIT License
- **Copyright**: Raffael Herrmann and QRCoder Contributors
- **Repository**: https://github.com/codebude/QRCoder
- **Usage**: QR code generation (`QrCode` module).

---

All other core components—including the MVVM framework, Combo execution engine, expression evaluator,
SVG icon loader, mouse gesture recognizer, and 3D stereoscopic radial menu renderers—are original
implementations written specifically for RotoPad.
