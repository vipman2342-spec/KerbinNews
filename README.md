# Kerbin News Network (KNN)

News reporters for your Kerbal Space Program flights. An add-on for [Lonapse](https://spacedock.info/mod/4786/Lonapse).

**Early version, still being tested.**

## Features
- Orla Kerman at the news desk and Finn in the field
- Interviews with Mission Control about flight events
- Kerbin news, adverts and fan letters
- Special reports for the Mun, Minmus, Duna and Eve
- Crew interviews and mission recaps
- A settings window in the stock KSP style

## Requirements
KSP 1.12.x and Lonapse.

## Install
Copy `GameData/KerbinNews` into your KSP `GameData` folder.

## Build
`dotnet build Source -c Release -p:KSPDIR="C:/path/to/Kerbal Space Program"`

The released DLL was built with Mono. The `dotnet` project has not been tested and may need extra game references.

## Bugs
Open an issue and attach your `KSP.log`.

## Licenses
- Code and text: MIT, see `LICENSE`.
- `Source/LonapseWrapper.cs`: from Lonapse by D3rpyy, CC0.
- Voice clips: generated with third-party voice models, see `GameData/KerbinNews/CREDITS.txt`. The MIT license does not replace their terms.

Made with help from Claude, an AI assistant that helped coding complicated parts during the development
