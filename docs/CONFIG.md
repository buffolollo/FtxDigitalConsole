# Local configuration

The app stores operator identity in `config.json`, created on first run next to
the running executable (for example `bin\Release\net10.0-windows\config.json`
or beside the published standalone EXE).

```json
{
  "Callsign": "",
  "Grid": ""
}
```

Enter your callsign and grid in the **Operator** fields of the main window.
Values are upper-cased and saved immediately; the open FT8/FT4 window updates
automatically. `config.json` is gitignored and must never be committed or shared.

If the file is missing or unreadable, the app creates a fresh empty one and
starts normally. The FT8/FT4 page uses `N0CALL` / `AA00` as placeholders until
you set your own details, and logs a reminder.
