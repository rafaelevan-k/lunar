<#
.SYNOPSIS
  Compiles a pixel shader (.hlsl) for WPF with the compiler that is part of Windows (d3dcompiler_47.dll). The result is kept in the repository,
  so a build needs no shader compiler.
#>
param(
    [Parameter(Mandatory)] [string] $Source,
    [Parameter(Mandatory)] [string] $Target,
    [string] $ShaderProfile = 'ps_2_0'
)
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System; using System.IO; using System.Runtime.InteropServices; using System.Text;
public static class ShaderCompiler
{
    [ComImport, Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IBlob { [PreserveSig] IntPtr Pointer(); [PreserveSig] IntPtr Size(); }
    [DllImport("d3dcompiler_47.dll")]
    static extern int D3DCompile(byte[] text, IntPtr size, [MarshalAs(UnmanagedType.LPStr)] string name, IntPtr defines, IntPtr includes,
        [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string profile, uint flags, uint effects, out IBlob code, out IBlob errors);
    static byte[] Bytes(IBlob blob) { var bytes = new byte[(int)blob.Size()]; Marshal.Copy(blob.Pointer(), bytes, 0, bytes.Length); return bytes; }
    public static int Compile(string source, string target, string profile)
    {
        var text = File.ReadAllBytes(source); IBlob code, errors;
        var result = D3DCompile(text, (IntPtr)text.Length, Path.GetFileName(source), IntPtr.Zero, IntPtr.Zero, "main", profile, 1 << 15, 0, out code, out errors);
        if (errors != null) Console.WriteLine(Encoding.ASCII.GetString(Bytes(errors)).TrimEnd('\0', '\n'));
        if (result != 0) throw new InvalidOperationException("The shader does not compile.");
        var bytes = Bytes(code); File.WriteAllBytes(target, bytes); return bytes.Length;
    }
}
'@
$size = [ShaderCompiler]::Compile((Resolve-Path $Source).Path, $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Target), $ShaderProfile)
Write-Output "$Target ($ShaderProfile, $size bytes)"
