# Parc Spend

Parc Spend is a Windows app for keeping track of what you own, what you owe, and where your money goes. Track balances manually, bring in spreadsheet and statement history, or connect Monzo and Trading 212 for account updates.

## Overview

See your net worth month by month, switch to accessible savings, and compare cash, Pots, investments, other assets, and debts. Hold the mouse button and drag between months to see the pound and percentage change. The comparison stays visible until you clear it.

In **Net worth**, review balances together and record a monthly snapshot. Import Excel workbooks with multiple balance tables or CSV history. Identical overlapping months are included once, and incomplete trailing columns are skipped. Imported balances are checked against saved Excel totals before you confirm.

![Parc Spend Overview showing a net worth trend and balance breakdown for fictional accounts](docs/screenshots/overview.png)

## Connected accounts

Connect Monzo accounts and Pots, or link a Trading 212 Stocks & Shares ISA to an existing investment entry using a read-only API key. Keep other balances manual. Investment balances appear together on the overview while retaining their individual entries.

Each provider has its own connection indicator. Refreshes update current balances while monthly history is recorded through the review flow. A failed Trading 212 refresh keeps the previous balance and update time. Settings also includes an About section with the installed app version.

## Activity

Find and filter transactions across Monzo and imported accounts. See which periods your records cover, distinguish pending payments from settled transactions, and link transfers so moving money between accounts does not inflate your spending. Split purchases across categories and track refunds and reimbursements.

![Parc Spend Activity showing fictional merchants and a demo current account](docs/screenshots/activity.png)

## Planning

Set one-off, calendar-month, or payday budgets. Compare a cash-flow forecast with and without planned purchases, and use a tracked balance or Monzo Pot to measure progress toward a savings goal.

![Parc Spend Planning showing sample budgets and a cash-flow forecast](docs/screenshots/planning.png)

**All screenshots use fictional demo data.** The balances, accounts, merchants, transactions, and plans were created for the documentation.

## Download

Get the [latest Windows x64 installer](https://github.com/samparchao/Parc-Spend/releases/latest). Releases include a SHA-256 checksum file. The installer is unsigned. You can also build the self-contained Windows x64 installer locally with Inno Setup 6.6 or newer.

```powershell
.\scripts\build-installer.ps1
```

The installer is written to `artifacts\installer\ParcSpend-Setup.exe`.

## Build and run

1. On Windows, install Visual Studio with the .NET desktop and Windows SDK build tools, plus the .NET 10 SDK.
2. Open Visual Studio Developer PowerShell in this repository and run the command below.
3. Launch `MonzoManager.exe` from the build output. Start with **Net worth → Add balance** or **Activity → Import statement**.

```powershell
msbuild .\MonzoManager.csproj -restore -p:Configuration=Debug -p:Platform=x64 -p:RestoreLockedMode=true
```

Parc Spend uses C# and WinUI 3. Manual balances, Excel and CSV imports, and planning work offline. For connection setup, import formats, backups, and monthly reviews, see the [usage guide](docs/usage.md).

## Privacy and local data

Parc Spend stores the workspace under `%APPDATA%\MonzoManager`. New saves and saved Monzo and Trading 212 credentials use Windows DPAPI for the current Windows user. The app reads older JSON files and encrypts them when they are saved again. Monzo sign-in and sync communicate with Monzo. Trading 212 refreshes request an account summary directly from Trading 212. Backups use password-based encryption and exclude provider credentials and tokens. CSV exports are readable files containing the values you export.

Parc Spend is an independent project and is unaffiliated with Monzo or Trading 212.
