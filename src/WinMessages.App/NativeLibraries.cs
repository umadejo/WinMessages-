using System.Runtime.InteropServices;

// Las funciones de Windows, solo de su carpeta: si no, una biblioteca falsa con el mismo nombre junto al programa se cargaría antes.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
