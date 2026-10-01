# Tokeny — main-page-ui

Jedyne źródło w kodzie: `web/src/styles.css` (blok `:root`, każdy kolor jako `light-dark(<jasny>, <ciemny>)`).
Motyw wybiera `color-scheme` na `:root`: brak `data-theme` = jasny, `data-theme='dark'` = ciemny,
`data-theme='system'` = `light dark` (za systemem).

## Kolory — shadcn/ui Neutral

Źródło: ui.shadcn.com/docs/theming, preset Neutral, bloki `:root` (jasny) i `.dark` (ciemny), pobrane 2026-10-01.
Wartości 1:1. Pominięte z presetu: `--popover`, `--popover-foreground` (brak popoverów), `--chart-*`, `--sidebar-*`.

| Token | Jasny | Ciemny |
| --- | --- | --- |
| `--background` | `oklch(1 0 0)` | `oklch(0.145 0 0)` |
| `--foreground` | `oklch(0.145 0 0)` | `oklch(0.985 0 0)` |
| `--card` | `oklch(1 0 0)` | `oklch(0.205 0 0)` |
| `--card-foreground` | `oklch(0.145 0 0)` | `oklch(0.985 0 0)` |
| `--primary` | `oklch(0.205 0 0)` | `oklch(0.922 0 0)` |
| `--primary-foreground` | `oklch(0.985 0 0)` | `oklch(0.205 0 0)` |
| `--secondary` | `oklch(0.97 0 0)` | `oklch(0.269 0 0)` |
| `--secondary-foreground` | `oklch(0.205 0 0)` | `oklch(0.985 0 0)` |
| `--muted` | `oklch(0.97 0 0)` | `oklch(0.269 0 0)` |
| `--muted-foreground` | `oklch(0.556 0 0)` | `oklch(0.708 0 0)` |
| `--accent` | `oklch(0.97 0 0)` | `oklch(0.269 0 0)` |
| `--accent-foreground` | `oklch(0.205 0 0)` | `oklch(0.985 0 0)` |
| `--destructive` | `oklch(0.577 0.245 27.325)` | `oklch(0.704 0.191 22.216)` |
| `--border` | `oklch(0.922 0 0)` | `oklch(1 0 0 / 10%)` |
| `--input` | `oklch(0.922 0 0)` | `oklch(1 0 0 / 15%)` |
| `--ring` | `oklch(0.708 0 0)` | `oklch(0.556 0 0)` |

## Kolory spoza presetu

Wartości z planu (palety Tailwind: green-700 / green-500, amber-700 / yellow-400).
Foregroundy dobrane do czytelności tekstu na pełnym kolorze: prawie biały na jasnych wariantach
(ciemne, nasycone tło), prawie czarny na ciemnych wariantach (jasne tło) — te same wartości co
`--foreground` w obu motywach presetu.

| Token | Jasny | Ciemny |
| --- | --- | --- |
| `--success` | `oklch(0.527 0.154 150.069)` | `oklch(0.723 0.219 149.579)` |
| `--success-foreground` | `oklch(0.985 0 0)` | `oklch(0.145 0 0)` |
| `--warning` | `oklch(0.555 0.163 48.998)` | `oklch(0.828 0.189 84.429)` |
| `--warning-foreground` | `oklch(0.985 0 0)` | `oklch(0.145 0 0)` |

## Skale

| Token | Wartość |
| --- | --- |
| `--radius` | `0.625rem` (preset Neutral) |
| `--radius-sm` | `calc(var(--radius) - 4px)` |
| `--radius-lg` | `calc(var(--radius) + 4px)` |
| `--space-1` … `--space-8` | `0.25rem` … `2rem`, krok `0.25rem` |
| `--font-sans` | `'Geist Variable', system-ui, sans-serif` (`@fontsource-variable/geist`, serwowany z buildu) |
| `--text-sm` / `--text-base` / `--text-lg` / `--text-xl` | `0.875rem` / `1rem` / `1.125rem` / `1.25rem` |

## Odstępstwa od presetu (impl-review F3, 2026-10-01)

| Co | Preset | Teraz | Powód |
| --- | --- | --- | --- |
| `--ring` (jasny) | `oklch(0.708 0 0)` | `oklch(0.556 0 0)` | 2.6:1 na białym → 4.7:1; WCAG 1.4.11 wymaga 3:1 dla wskaźnika focusu. Ciemny bez zmian (`0.556`). |
| `.badge-muted` tło | `--muted` | `--background` | `--muted-foreground` na `--muted` dawało ok. 4.3:1 przy 14px; na `--background` 4.73:1 (jasny), 7.63:1 (ciemny). |
