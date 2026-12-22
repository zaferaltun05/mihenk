# Dependencies

| Package | Why |
|---|---|
| Microsoft.Web.WebView2 | Shows the HTML interface inside the WinForms window |
| Microsoft.Data.Sqlite | Stores internet measurements and outages |
| System.Management | Reads drivers, services, disk status and battery data from WMI |
| Windows SDK projection (`net10.0-windows10.0.19041.0`) | Part of the .NET SDK target, not a package. Opens PDF pages (Windows.Data.Pdf) and recognises text (Windows.Media.Ocr) without a third-party library |
| xUnit, Microsoft.NET.Test.Sdk | Tests only, not shipped |

The interface uses no JavaScript or CSS library.
