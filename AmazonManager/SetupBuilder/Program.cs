using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32;

Console.Title = "Files - Amazon Account Manager Installer";
Console.WriteLine("==================================================");
Console.WriteLine("  Files - Amazon Account Manager (v4.3.5 x64)");
Console.WriteLine("==================================================");
Console.WriteLine();

string tempDir = Path.Combine(Path.GetTempPath(), $"FilesAmazonManagerSetup_{Environment.ProcessId}");

try
{
    Console.WriteLine("[1/4] Extracting installation package...");
    Directory.CreateDirectory(tempDir);

    using (Stream? payloadStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
    {
        if (payloadStream is null)
            throw new InvalidOperationException("Embedded installation payload was not found.");

        string zipPath = Path.Combine(tempDir, "payload.zip");
        using (FileStream fs = File.Create(zipPath))
            payloadStream.CopyTo(fs);

        ZipFile.ExtractToDirectory(zipPath, tempDir, overwriteFiles: true);
        File.Delete(zipPath);
    }

    Console.WriteLine("[2/4] Trusting package signing certificate & enabling trusted sideload...");
    string cerPath = Path.Combine(tempDir, "Files.App_4.3.5.0_x64.cer");
    if (!File.Exists(cerPath))
        throw new FileNotFoundException("Certificate file not found.", cerPath);

    X509Certificate2 cert = X509CertificateLoader.LoadCertificateFromFile(cerPath);
    InstallCertificate(cert, StoreName.Root);
    InstallCertificate(cert, StoreName.TrustedPeople);
    EnsureTrustedAppsSideloadEnabled();

    Console.WriteLine("[3/4] Installing Windows App Runtime dependencies and Files app...");
    string bundlePath = Path.Combine(tempDir, "Files.App_4.3.5.0_x64.msixbundle");
    string depsDir = Path.Combine(tempDir, "Dependencies");
    string familyFile = Path.Combine(tempDir, "package_family.txt");

    string psScriptPath = Path.Combine(tempDir, "install.ps1");
    string psScript = """
        $ErrorActionPreference = 'Stop'
        $depsDir = $args[0]
        $bundlePath = $args[1]
        $familyFile = $args[2]

        $allPackages = @(Get-ChildItem -Path $depsDir -File | Where-Object { $_.Extension -in '.appx', '.msix' } | Sort-Object Name | ForEach-Object { $_.FullName })

        foreach ($dep in $allPackages) {
            try {
                Write-Host "  Installing $([System.IO.Path]::GetFileName($dep))..."
                Add-AppxPackage -Path $dep -ErrorAction Stop
            } catch {
                $hr = $_.Exception.HResult
                if ($hr -eq -2147009281 -or $_.Exception.Message -match '0x80073D06') {
                    Write-Host "  Already satisfied (newer version installed): $([System.IO.Path]::GetFileName($dep))"
                } else {
                    Write-Warning "Dependency note ($([System.IO.Path]::GetFileName($dep))): $($_.Exception.Message)"
                }
            }
        }

        Write-Host "  Installing Files.App_4.3.5.0_x64.msixbundle..."
        Add-AppxPackage -Path $bundlePath -ForceApplicationShutdown -ForceUpdateFromAnyVersion -ErrorAction Stop

        $pkg = Get-AppxPackage -Name 'FilesDev' | Select-Object -First 1
        if ($null -eq $pkg) {
            throw 'FilesDev package was not registered for the current user after Add-AppxPackage.'
        }

        $pkg.PackageFamilyName | Set-Content -Path $familyFile -Encoding ASCII
        """;
    File.WriteAllText(psScriptPath, psScript);

    var psi = new ProcessStartInfo
    {
        FileName = "powershell.exe",
        Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{psScriptPath}\" \"{depsDir}\" \"{bundlePath}\" \"{familyFile}\"",
        UseShellExecute = false,
        CreateNoWindow = false,
    };

    using Process proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to launch PowerShell.");
    proc.WaitForExit();

    if (proc.ExitCode != 0)
        throw new InvalidOperationException($"Package installation failed with exit code {proc.ExitCode}.");

    if (!File.Exists(familyFile))
        throw new InvalidOperationException("Installation finished without registering FilesDev.");

    string familyName = File.ReadAllText(familyFile).Trim();

    Console.WriteLine("[4/4] Launching Files - Amazon Account Manager...");
    if (!string.IsNullOrWhiteSpace(familyName))
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"shell:AppsFolder\\{familyName}!App",
            UseShellExecute = true,
        });
    }

    Console.WriteLine();
    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine("Installation completed successfully!");
    Console.ResetColor();
    Console.WriteLine("You can launch 'Files - Dev' anytime from the Start Menu or Win+R -> files-dev.exe");
    Console.WriteLine();
    Console.WriteLine("Press any key to close...");
    Console.ReadKey(true);
    return 0;
}
catch (Exception ex)
{
    Console.WriteLine();
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine($"Installation failed: {ex.Message}");
    Console.ResetColor();
    Console.WriteLine();
    Console.WriteLine("Press any key to close...");
    Console.ReadKey(true);
    return 1;
}
finally
{
    try
    {
        if (Directory.Exists(tempDir))
            Directory.Delete(tempDir, recursive: true);
    }
    catch
    {
    }
}

static void InstallCertificate(X509Certificate2 cert, StoreName storeName)
{
    using var store = new X509Store(storeName, StoreLocation.LocalMachine);
    store.Open(OpenFlags.ReadWrite);
    if (!store.Certificates.Find(X509FindType.FindByThumbprint, cert.Thumbprint, validOnly: false).Any())
        store.Add(cert);
}

static void EnsureTrustedAppsSideloadEnabled()
{
    try
    {
        using RegistryKey? key = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock");
        key?.SetValue("AllowAllTrustedApps", 1, RegistryValueKind.DWord);
    }
    catch
    {
    }
}
