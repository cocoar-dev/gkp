# Import data

The catalog works without any import: people can enter every place. An optional tool delivers places of [Overture Maps](https://overturemaps.org) and [OpenStreetMap](https://www.openstreetmap.org), and what [Wikidata](https://www.wikidata.org) adds to them.

An import has two halves. The tool only delivers. The service checks the delivery and publishes it when somebody asks for it, on the page [Imports](administration.md#imports) or from the command line.

## Deliver

The tool is not in the container image. It runs from the source and needs the .NET SDK that [global.json](../global.json) names. It writes into the schema `intake` and nowhere else. Give it a role of its own with the rights of [importer-role.sql](../database/importer-role.sql).

```sh
export GKP_IMPORT_CONNECTION="Host=…"
dotnet run --project tools/Gkp.Import -c Release -- overture --region vienna
dotnet run --project tools/Gkp.Import -c Release -- osm --region vienna
dotnet run --project tools/Gkp.Import -c Release -- wikidata --region vienna
```

| Option | Meaning |
|---|---|
| `--region` | A name of [regions.json](../tools/Gkp.Import/regions.json), or any other name together with `--bbox`. A country reaches to its border, a city is a rectangle. |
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

```sh
ConnectionStrings__Catalog="Host=…" dotnet Gkp.Platform.dll publish --source overture --region vienna
```

This checks the latest delivery of the region and publishes it, unless a finding forbids it. `--force` publishes anyway. What the findings mean stands under [Imports](administration.md#imports).
