# Import data

The catalog works without any import: people can enter every place. An optional tool delivers places of [Overture Maps](https://overturemaps.org) and [OpenStreetMap](https://www.openstreetmap.org), and what [Wikidata](https://www.wikidata.org) adds to them.

An import has two halves. The tool only delivers, into the schema `intake` and nowhere else. The service checks the delivery and publishes it. Give the tool a role of its own with the rights of [importer-role.sql](../database/importer-role.sql).

## Keep regions up to date

The tool is part of the container image. Started with `serve` it stays, and fetches what the service asks for: the regions that somebody chose in the [administration](administration.md#regions).

```yaml
services:
  import:
    image: ghcr.io/cocoar-dev/gkp:<version>
    entrypoint: [dotnet, import/Gkp.Import.dll, serve]
    environment:
      GKP_IMPORT_CONNECTION: Host=db;Database=gkp;Username=gkp_importer;Password=…
    healthcheck: { disable: true }
    restart: unless-stopped
    depends_on: [gkp]
```

It needs the way out to the internet, and room in `/tmp` for the extract of a country, which can be several gigabytes. `TMPDIR` names another folder. Each import is a process of its own, so one that needs more memory than the container may have fails alone, and its [run](administration.md#runs) says so.

The countries and their borders are those of the [Geofabrik](https://download.geofabrik.de) extracts, © OpenStreetMap contributors.

## Deliver once

For a city, or an area of your own. This needs the source and the .NET SDK that [global.json](../global.json) names.

```sh
export GKP_IMPORT_CONNECTION="Host=…"
dotnet run --project tools/Gkp.Import -c Release -- overture --region vienna
dotnet run --project tools/Gkp.Import -c Release -- osm --region vienna
dotnet run --project tools/Gkp.Import -c Release -- wikidata --region vienna
```

| Option | Meaning |
|---|---|
| `--region` | A country or a state such as `austria` or `us-florida`, a city of [regions.json](../tools/Gkp.Import/regions.json), or any other name together with `--bbox`. A country reaches to its border, a city is a rectangle. |
| `--bbox` | A rectangle in degrees: `west,south,east,north`. |
| `--file` | For `osm` and `wikidata`: an extract of OpenStreetMap (`.osm.pbf`) that covers the area, as a path or an `https` address |
| `--release` | For `overture` the release, otherwise the latest. For `osm` the date of the data, when the file does not say it. |

### What each source brings

| Source | What it brings | License |
|---|---|---|
| Overture Maps | Most of the places, with address, phone and website. Companies that nobody visits on the way are left out and counted, such as law firms, builders and offices. | CDLA-Permissive-2.0, Apache-2.0 or CC0-1.0, by record |
| OpenStreetMap | Positions that people checked on site, and opening hours. Hours that the tool does not understand completely are left out and counted. | [ODbL](https://www.openstreetmap.org/copyright), © OpenStreetMap contributors |
| Wikidata | Short descriptions, other names, the website, a picture, and how well known a place is. It never adds a place. | [CC0](https://creativecommons.org/publicdomain/zero/1.0/) |

Wikidata comes last, because it asks for the items that the extract of OpenStreetMap names. The pictures are files of Wikimedia Commons, which takes only ten questions a minute: a large city needs a quarter of an hour, a country several hours. Each picture has a license of its own, and whoever shows it has to name the author and the license next to it.

## Publish

What the service asked for is checked and published by itself. Everything else waits on the page [Imports](administration.md#imports), or for the command line:

```sh
ConnectionStrings__Catalog="Host=…" dotnet Gkp.Platform.dll publish --source overture --region vienna
```

This checks the latest delivery of the region and publishes it, unless a finding forbids it. `--force` publishes anyway. What the findings mean stands under [Imports](administration.md#imports).
