<img src="assets/thumb.png" alt="Franchise Finder">

# Franchise Finder for Jellyfin

A Jellyfin **12.4** plugin that recommends titles **already in your library**: it never suggests anything you don't have.

- **Detail pages** get two rows:
  - **More from &lt;Franchise&gt;**: the whole franchise, films and series together. Its order: your own collection in "next up" order, then spin-offs, then extras such as Lego, parodies and specials.
  - **More like this**: similar titles from outside the franchise, with at most 2 from any other franchise.
- **Home screen**, per user:
  - **Next in your franchises** (each user can hide it);
  - **Top picks for you**;
  - two **Because you watched &lt;title&gt;** rows.
- **Nightly playlist**: a private "Recommended for you" playlist per user, for apps that don't run jellyfin-web, such as Android TV and Streamyfin.

Franchises are built nightly by merging TMDB collections with Wikidata *media franchise* / *part of the series*
links. This is how The Clone Wars, Rogue One or The Mandalorian end up next to the Star Wars saga. You can merge, split or
rename franchises on the settings page.

## Install
1. Install **File Transformation** (it injects the rows into jellyfin-web). It's available from the
   `https://www.iamparadox.dev/jellyfin/plugins/manifest.json` repository.
2. Dashboard → Plugins → Repositories → add
   `https://raw.githubusercontent.com/smokke04/jellyfin-plugin-franchise-finder/main/manifest.json`,
   then install **Franchise Finder** from the catalogue and restart Jellyfin.
3. Dashboard → Plugins → Franchise Finder: enter a **TMDB API key** (v3). Then run Scheduled Tasks → Franchise Finder →
   **Refresh recommendation data** once; after that it runs nightly.

## Franchise overrides
JSON on the settings page. Keys are `movie:<tmdb id>` or `tv:<tmdb id>`; franchises are referred to by id
(`wd:Q462`) or name.

```json
{
  "merge": [["The Lord of the Rings", "Middle-earth"]],
  "franchises": {
    "Star Wars": { "extras": ["movie:74849"], "remove": [], "add": [], "spinOffs": [], "main": [] },
    "Marvel Cinematic Universe": { "name": "Marvel", "big": true }
  }
}
```

## Build
.NET 10 SDK:

```sh
dotnet build -c Release
dotnet Jellyfin.Plugin.Recommender.Tests/bin/Release/net10.0/Jellyfin.Plugin.Recommender.Tests.dll
```

Releases: push a `vX.Y.Z` tag. CI attaches the zip to a GitHub release and adds it to `manifest.json`.

## License
GPL-3.0, as Jellyfin plugins are.
