# EnemyListHP

Displays enemies' remaining HP percentage next to their names in the FFXIV enemy list.

![EnemyListHP Preview](images/preview.jpg)

Forked from [NightmareXIV/EnmityHp](https://github.com/NightmareXIV/EnmityHp). Uses native UI text nodes and adds:
- Decimal places (0–3)
- Font, font size (6–21 pt), and name gap (0–20 px)
- Custom text color
- Automatic cast bar avoidance

> Default 0 decimal places uses standard rounding, so it may differ from the target bar (which rounds down) by 1% (e.g., 99.8% shows as 100%).
