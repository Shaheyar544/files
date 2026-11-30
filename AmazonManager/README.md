# Files - Amazon Account Manager

Custom fork of Files (v4.3.5) with Amazon Account Management columns, Google Sheets 2-way sync, and Windows 10 1809 (`10.0.17763.0`) compatibility targeting.

## Added Features
- **Details Layout Columns (visible by default, sortable, persisted in `amazon_account_metadata.json` with NTFS FRN tracking):**
  - `DeliveryDate`, `ReturnDate`, `ExpectedRrDate` (`ReturnDate + 30 days` with live countdown counter)
  - `AccountBalance` (plain numeric with amber highlight)
  - `AccountStatus` (`Digital Purchase Active`, `Active`, `Closed`)
  - `Country` (`UK`, `UAE`, `SA`, `IT`, `US`, `DE`, `FR`, `ES`, `CA`, `JP`, `IN`, `AU` + custom)
  - `Email`, `Password`, `MasterRecoveryEmail` (inline edit + hover Copy buttons)
- **Google Sheets 2-Way Sync:**
  - Configured in **Settings -> Layout -> Google Sheets sync**
  - Ready-to-deploy script: `AmazonManager/AmazonAccounts-GoogleAppsScript.gs`

## Building & Deploying (x64)
1. **Debug build + local Appx registration:**
   ```powershell
   msbuild src\Files.App\Files.App.csproj -t:Build -p:Configuration=Debug -p:Platform=x64 -p:AppxBundle=Never -p:GenerateAppxPackageOnBuild=false
   Add-AppxPackage -Register src\Files.App\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\AppX\AppxManifest.xml -ForceApplicationShutdown
   ```
2. **Release signed MSIX bundle:**
   Generate a self-signed cert (`.github/scripts/Generate-SelfCertPfx.ps1`), then build with `-p:Configuration=Release -p:Platform=x64 -p:AppxBundlePlatforms=x64 -p:AppxBundle=Always -p:GenerateAppxPackageOnBuild=true -p:UapAppxPackageBuildMode=SideloadOnly`.
   Source for the offline installer wrapper is in `AmazonManager/SetupBuilder/`.

## Current Diagnostic Note (`10.0.17763.2928`)
`Directory.Build.props` and `src\Files.App\Package.appxmanifest` lower `MinimalWindowsVersion` / `MinVersion` to `10.0.17763.0` and `Package.Current.InstalledLocation.Path` is used instead of `InstalledPath`. On Windows 10 `10.0.17763.2928`, the Release MSIX installs cleanly, then closes right after launch — check `%LocalAppData%\Packages\FilesDev_ykqwq8d6ps0ag\LocalState\debug_*.log` and Windows Application Event Log when testing/debugging directly on the target machine.
