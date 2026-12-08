# TimeTrackerDotnet

## Installation
- Have .net 10 SDK installed
- Clone the repository
- run ``dotnet publish TimeTracker.sln``

The binary is the build into ``bin\Release\net10.0``

## First Time Usage
On first start an empty ``TimeTracker.csv`` is created in the application data folder
(``%APPDATA%\TimeTracker`` on Windows, ``~/.config/TimeTracker`` on Linux) and loaded automatically.
If the last used file is missing, it is recreated empty at its old location, as long as its folder still exists.

To use an existing file instead, load it with the browse button. Each line looks like this:
```
03.09.2026;08:30;13:00;;Your first entry;
```

The csv file does not have a header.
## Working Time Rules
Work and active travel count as working time, passive travel is recorded separately.

Since 01.12.2026 the following rules apply (earlier days are calculated as before with 8 target hours):
- Work and active travel count up to 10 h a day, the rest is not counted
- Work and active travel get a surcharge of 25% on Saturday and 100% on Sunday
- Passive travel on a day without work counts up to the daily target hours
- Passive travel on a day with work counts fully up to 6 h, the rest by half

Time that is not counted is shown in the column *Loss* of the daily overview.

Half a day sick is entered with *Sick (half day)...*: half of the daily target hours of that day are credited,
e.g. 5 h work + 4 h sick = 1 h overtime. The credit is not work, so it is neither limited to 10 h nor surcharged,
and it is not credited on weekends. It is stored as a record with the comment ``Krank``:
```
07.12.2026;00:00;04:00;;Krank;;
```

Overtime paid out is entered with *Payout...*: the hours are subtracted from the overtime on the chosen day, independent
of any other record of that day; a day with a payout only has no target. The dialog shows the current overtime and warns
if more is paid out. As a payout may exceed a day, it is stored as one record with the hours in the comment
(``,`` or ``.`` as decimal separator); a record ``Auszahlung`` without hours in the comment counts its duration:
```
31.12.2026;00:00;00:00;;Auszahlung: 100;;
```
The rules are defined as rule sets with a start date in `WorkingTimeRules.CreateDefault`, a rule change only needs a further rule set.

The daily target hours (default 8) can be set in ``TimeTrackerSettings.json`` in the application data folder:
```json
{
  "DailyTargetHours": 7.5
}
```

The position and size of the window are stored in ``TimeTrackerWindow.json`` in the same folder when the window closes,
separately for each monitor setup (number of monitors, their arrangement, resolution and scaling), and restored at the
next start with the same setup. A position that is no longer on a monitor is ignored.

## TimeTrack View

The tab *TimeTrack* shows each day as blocks without gaps:
- The work starts with the first work of the day and contains the break required by law for the work and active
  travel of the day: none up to 6 h, 30 min up to 9 h, 45 min beyond. The copy button copies start, end and break.
- Travel before the first work is put directly before it, travel after the last work directly after it, each in the
  recorded order. Travel between work is split into halves before and after the work, an odd minute goes after it.
- On a day with travel only, the travel starts with the first record in the recorded order.
- The travel columns show the first start and the last end of each kind. A time on the day before or after is marked
  with (-1) or (+1).

## Export to TimeTrack

*Export to TimeTrack...* on the tab *TimeTrack* writes the days since 01.12.2026 as shown there into the offline database
of the TimeTrack Python app (`%USERPROFILE%\.local\share\timetracker\timetracker.db`, or `TIMETRACKER_DB`), which sends
them to TimeTrack with its next sync. The dialog first shows what would be exported.

- Each block of the tab is one clock record, the work with the break shown there.
  Passive travel is tagged ``Passive Reisezeit (Mix Arbeitszeit + Reisezeit)``, on a day with passive travel only
  ``Passive Reisezeit (Reiner Reisetag)``.
- Only records of earlier exports are changed, recognized by their UUID: a repeated export updates them and removes
  those no longer exported. All other records in the database, e.g. of other users, are left alone.
