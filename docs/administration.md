# Administration

What you see here depends on your [permissions](operation.md#permissions).

| Page | Permission |
|---|---|
| State, Activities, People and services | `admin` |
| Regions, Runs, Imports | `publish` |
| Data quality | `edit` |

## State

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/state-dark.webp">
  <img src="img/state-light.webp" alt="The state of the service: one thing needs attention, everything else is fine">
</picture>
</p>

The headline says whether something needs you. What does stands on top, with the way to fix it:

- no backup is known, the last one failed or it is overdue,
- the data of a region are too old, or it could not be fetched,
- a delivery waits for a decision,
- the import tool does not run although regions are chosen,
- the sign-in does not answer.

[Settings](operation.md#health-and-backup) decide what is too old.

## Activities

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/activities-dark.webp">
  <img src="img/activities-light.webp" alt="What was done, day by day, with who did it">
</picture>
</p>

Everything that happened, the newest first. Narrow it to a topic, or click a name to see only what that person did. What a report says is only shown to people who may edit.

## People and services

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/people-dark.webp">
  <img src="img/people-light.webp" alt="Who uses the catalog, what they may do and how often they came in the last 30 days">
</picture>
</p>

Who used the catalog in the last 30 days, what they may do and in which way they came: with the user interface, with an assistant or as a program. The service counts requests by day and forgets them after 90 days. It keeps no IP address, no path and nothing of what somebody looked for. Whoever signs in without a permission for GKP is not noted.

With [Modgud](https://github.com/cocoar-dev/modgud) as the identity provider, the page also shows

- who has access but was not here yet,
- the groups that give the permissions,
- which assistants people connected. **Disconnect** ends such a connection at once.

People and their groups are managed at the identity provider. **Manage users and groups** leads there.

## Regions

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/regions-dark.webp">
  <img src="img/regions-light.webp" alt="A map of countries and states, coloured by whether their places are up to date, on their way or need somebody, next to the list of the chosen ones">
</picture>
</p>

The map shows of which countries the catalog has places. Choose one, on the map or by its name, and **Keep up to date**: its places come within minutes or hours, and are fetched again from time to time. Very large countries are divided, for example into states. This needs the [import tool](import.md#keep-regions-up-to-date).

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/region-dark.webp">
  <img src="img/region-light.webp" alt="One country on the map, with what each source delivered and what is on its way">
</picture>
</p>

- Each source comes by itself, and only one import runs at a time. The [schedule](#runs) says how often, and at which time of the day. What somebody chose just now does not wait for it.
- What passes the [check](#imports) is published without asking. Anything else waits for your decision, and the older data stay.
- **Fetch now** does not wait for the next time.
- **Stop** keeps the places. They only get no news any more.
- **Runs of this region** shows what was fetched so far.

## Runs

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/runs-dark.webp">
  <img src="img/runs-light.webp" alt="What is being fetched, what comes next, and the schedule of each source with the buttons to change, pause or start it">
</picture>
</p>

What the service fetches by itself for the [regions](#regions): what runs now, what comes next, and what became of every run so far. **Details** says what a run changed in the catalog, what the check found, and what the import tool left out. **With problems** shows only the runs that failed, were rejected or wait for you.

Each source has a schedule:

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/schedule-dark.webp">
  <img src="img/schedule-light.webp" alt="The schedule of a source: the days between two runs, and the hours in which a run may begin">
</picture>
</p>

- **Change** sets the days between two runs of the same region, and the hours in which a run may begin. One that takes longer goes on after them. The hours are those of your time zone and stay the same in summer. New regions do not wait for them.
- **Pause** fetches nothing of the source any more, not even for a new region. A run that has begun comes to its end.
- **Start now** fetches the source anew for all regions, also during the day.

When a run failed, the service tries again after 6 hours. **Try again** does not wait for that. Who changed a schedule stands under [Activities](#activities).

## Imports

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/imports-dark.webp">
  <img src="img/imports-light.webp" alt="New deliveries that wait for a check, and checked ones that are ready or blocked">
</picture>
</p>

What the service asked for by itself for a [region](#regions) is here only when something is wrong with it. For everything else that an [import tool](import.md) delivers, a person decides:

1. **Check** compares the delivery with what is published already.
2. Read the findings. A delivery is *blocked* when it is older than the published one, covers less, or when more than a tenth of the records are missing: then it is more likely broken than the world.
3. **Publish** puts it into the catalog, or **Reject** drops it. **Publish anyway** is for a blocked one that you know to be right.

What people entered stays. A place that is missing in a delivery is not closed.

## Data quality

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/quality-dark.webp">
  <img src="img/quality-light.webp" alt="How many places there are, how old the data of each region are and which facts are known">
</picture>
</p>

How many places there are, how fresh each region is, and for how many places a fact is known. The numbers of open conflicts and matching cases show where care is worth it most.
