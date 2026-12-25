# Administration

What you see here depends on your [permissions](operation.md#permissions).

| Page | Permission |
|---|---|
| State, Activities, People and services | `admin` |
| Imports | `publish` |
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
- the data of a region are too old,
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

## Imports

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/imports-dark.webp">
  <img src="img/imports-light.webp" alt="New deliveries that wait for a check, and checked ones that are ready or blocked">
</picture>
</p>

An [import tool](import.md) delivers, and a person decides:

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
