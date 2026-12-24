# Look after places

With the permission to edit, the navigation has **Care**, and every place has the button **Edit**. **Add place** is at the top right.

## What counts

A place collects what sources and people say. Out of that the catalog makes one value for each fact:

1. What a person entered counts more than any source.
2. If a source says something else later, the place shows a **conflict**. The value of the person still counts until somebody decides.
3. Without an entry, the source that is best for that kind of fact counts.

No change is ever lost: the history knows every value, and an entry can be retracted.

## Edit a place

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/edit-dark.webp">
  <img src="img/edit-light.webp" alt="The form to edit a place, with the position on the map next to it">
</picture>
</p>

Change what you know better and leave the rest. Only what you change becomes an entry of yours. Click the map or drag the marker to set the position.

If somebody changes the place at the same time, the page takes over their values, keeps yours and asks you to check.

### Opening hours

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/edit-hours-dark.webp">
  <img src="img/edit-hours-light.webp" alt="The editor for opening hours with several days and their times">
</picture>
</p>

- If a place closes after midnight, enter the time of the next day, such as `02:00`.
- **Copy to all days** saves typing.
- **Add season** is for hours that differ in summer or winter.
- **Add exception** is for single days, such as Christmas Eve.
- **On public holidays** says whether the hours are the same then, or the place is closed.
- *Unknown* and *Closed* are not the same. Choose *Unknown* for a day you know nothing about.

### Where you know it from

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/edit-origin-dark.webp">
  <img src="img/edit-origin-light.webp" alt="The fields for the origin of the values: a link, a note, the day, an end and the switch to pin">
</picture>
</p>

At the end of the form you say where the values are from. It applies to everything that changes with this save.

| Field | Use |
|---|---|
| **Link to the reference** and **Note on the origin** | Others can check it later. |
| **Observed on** | How fresh the value is. |
| **Valid only through** | After that day the sources count again. Good for a renovation. |
| **Pin the values** | Later imports report no conflict any more. Good for what you know for certain. |

### Pictures

Pictures come from Wikimedia Commons only. The page of the file names the author and the license, and both stand next to the picture wherever it is shown.

## Decide a conflict

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/conflict-dark.webp">
  <img src="img/conflict-light.webp" alt="The page of a museum where a source gives other opening hours than the person who checked them">
</picture>
</p>

Both values stand side by side with their origin. **Confirm my value** keeps yours, **Use the source** retracts it.

## Sources and history

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/sources-dark.webp">
  <img src="img/sources-light.webp" alt="The sources of a place: own values and imported records">
</picture>
</p>

**Sources** shows your own values and every imported record. Here you retract an entry or undo a merge. A record that is *missing in the latest import* says nothing about whether the place still exists.

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/history-dark.webp">
  <img src="img/history-light.webp" alt="The history of a place with who changed what and when">
</picture>
</p>

**History** shows who changed what, with the value before and after.

## Add a place

**Add place** needs a name, a kind and a position. If the catalog has something similar nearby, it asks first, so that no place is entered twice.

## Closed, withdrawn or merged

No place is ever deleted, because others may have kept its identifier. The menu next to **Edit** has three ways instead:

| You choose | When | What happens |
|---|---|---|
| **Permanently closed** | The business closed down | The place stays, marked as closed. The search leaves it out unless somebody asks for closed ones. |
| **Withdraw entry** | It should never have been in the catalog | It disappears from the search. **Reinstate** brings it back. |
| **Merge into another place** | Two entries mean the same place | The old identifier leads to the remaining place. It can be undone. |

## Reports

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/reports-dark.webp">
  <img src="img/reports-light.webp" alt="Three reports with the buttons to fix, settle or decline them">
</picture>
</p>

People report what they notice. A report changes nothing by itself.

- **Fix it** opens the form with the report on top. Saving settles the report.
- **Mark as closed** does it in one step.
- **Settled** is for what is right already, **Not right** for what is not. You can add an answer to the person.

## Matching

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/matching-dark.webp">
  <img src="img/matching-light.webp" alt="A record of a source next to the place of the catalog that may be the same">
</picture>
</p>

An import finds out which records mean the same place. When it is not certain, it asks here instead of guessing, the best known places first.

- **Does this place exist already?** Compare name, address, phone and distance. **Merge** if it is the same, or leave it as a place of its own.
- **Does the record still describe the same place?** A source sometimes gives the identifier of a closed restaurant to the next one in the same rooms. Say whether it is still the same place.

Until somebody decides, nothing is mixed up: a new record is a place of its own, and a changed one does not count yet.
