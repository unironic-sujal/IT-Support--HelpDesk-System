---
name: "HelpDesk IT Support"
description: "Sharp technical light-mode design system for an internal IT Support HelpDesk with deep plum primary, amber gold accents, and crisp hairline borders."
---

## Overview

HelpDesk IT Support is an internal enterprise service portal built for employees raising IT requests, support engineers resolving tickets against SLA targets, and managers approving access. The interface pairs a calm, structured light canvas with crisp `1px` hairline borders, zero drop shadows, and generous airy spacing so ticket references, priority levels, and dynamic form rules scan effortlessly.

The visual style is **Sharp Technical**: `4px` corners on inputs and buttons, `6px` corners on cards, and tonal surface layering that separates primary work areas from metadata without visual noise.

## Colors

The palette anchors on a deep plum primary (`#5300B7` / `#6D28D9`) for primary actions and active navigation, paired with a warm amber-gold secondary (`#9B4500` / `#B45309`) for high-attention highlights and approval states. Semantic status colors are reserved strictly for ticket priority, SLA health, and validation feedback—never used decoratively.

```yaml
colors:
  success: "#15803D"
  on-success: "#FFFFFF"
  success-container: "#DCFCE7"
  on-success-container: "#14532D"
  warning: "#B45309"
  on-warning: "#FFFFFF"
  warning-container: "#FEF3C7"
  on-warning-container: "#78350F"
  info: "#0369A1"
  on-info: "#FFFFFF"
  info-container: "#E0F2FE"
  on-info-container: "#0C4A6E"
  light:
    primary: "#5300B7"
    on-primary: "#FFFFFF"
    primary-container: "#6D28D9"
    on-primary-container: "#DAC5FF"
    secondary: "#9B4500"
    on-secondary: "#FFFFFF"
    secondary-container: "#FD8A42"
    on-secondary-container: "#682C00"
    tertiary: "#6B3000"
    on-tertiary: "#FFFFFF"
    tertiary-container: "#8F4200"
    on-tertiary-container: "#FFC19E"
    error: "#BA1A1A"
    on-error: "#FFFFFF"
    error-container: "#FFDAD6"
    on-error-container: "#93000A"
    background: "#F9F8FB"
    on-background: "#1D1A24"
    surface: "#F9F8FB"
    surface-dim: "#DFD7E5"
    surface-bright: "#FFFFFF"
    surface-container-lowest: "#FFFFFF"
    surface-container-low: "#F4F1F8"
    surface-container: "#EDE8F4"
    surface-container-high: "#E6E0EE"
    surface-container-highest: "#DFD7E8"
    on-surface: "#1D1A24"
    surface-variant: "#E9DFF4"
    on-surface-variant: "#4A4455"
    outline: "#7B7486"
    outline-variant: "#CCC3D7"
    inverse-surface: "#332F39"
    inverse-on-surface: "#F6EEFC"
    inverse-primary: "#D3BBFF"
  dark:
    primary: "#D3BBFF"
    on-primary: "#3F008D"
    primary-container: "#6D28D9"
    on-primary-container: "#DAC5FF"
    secondary: "#FFB68E"
    on-secondary: "#532200"
    secondary-container: "#AB4C00"
    on-secondary-container: "#FFE2D5"
    tertiary: "#FFB68B"
    on-tertiary: "#522300"
    tertiary-container: "#8F4200"
    on-tertiary-container: "#FFC19E"
    error: "#FFB4AB"
    on-error: "#690005"
    error-container: "#93000A"
    on-error-container: "#FFDAD6"
    background: "#15121B"
    on-background: "#E8E0EE"
    surface: "#15121B"
    surface-dim: "#15121B"
    surface-bright: "#3C3742"
    surface-container-lowest: "#100D16"
    surface-container-low: "#1D1A24"
    surface-container: "#221E28"
    surface-container-high: "#2C2833"
    surface-container-highest: "#37333E"
    on-surface: "#E8E0EE"
    surface-variant: "#4A4455"
    on-surface-variant: "#CCC3D7"
    outline: "#958DA1"
    outline-variant: "#4A4455"
    inverse-surface: "#E8E0EE"
    inverse-on-surface: "#332F39"
    inverse-primary: "#7331DF"
```

## Typography

A three-role Google Fonts system balances approachability with technical precision: **Outfit** gives page headings and card titles a crisp geometric presence, **Source Sans 3** ensures effortless legibility across dense ticket descriptions and form labels, and **JetBrains Mono** locks ticket references (`IT-000001`), asset tags, and timestamps to tabular alignment.

```yaml
typography:
  display-md:
    fontFamily: "Outfit"
    fontSize: 36px
    fontWeight: 600
    lineHeight: 44px
    letterSpacing: -0.5px
  display-md-mobile:
    fontFamily: "Outfit"
    fontSize: 28px
    fontWeight: 600
    lineHeight: 36px
    letterSpacing: -0.25px
  headline-lg:
    fontFamily: "Outfit"
    fontSize: 28px
    fontWeight: 600
    lineHeight: 36px
    letterSpacing: -0.25px
  headline-md:
    fontFamily: "Outfit"
    fontSize: 22px
    fontWeight: 600
    lineHeight: 28px
    letterSpacing: -0.15px
  title-lg:
    fontFamily: "Outfit"
    fontSize: 18px
    fontWeight: 600
    lineHeight: 24px
    letterSpacing: 0px
  title-md:
    fontFamily: "Source Sans 3"
    fontSize: 16px
    fontWeight: 600
    lineHeight: 24px
    letterSpacing: 0px
  body-lg:
    fontFamily: "Source Sans 3"
    fontSize: 16px
    fontWeight: 400
    lineHeight: 24px
    letterSpacing: 0px
  body-md:
    fontFamily: "Source Sans 3"
    fontSize: 14px
    fontWeight: 400
    lineHeight: 20px
    letterSpacing: 0px
  body-sm:
    fontFamily: "Source Sans 3"
    fontSize: 13px
    fontWeight: 400
    lineHeight: 18px
    letterSpacing: 0px
  label-lg:
    fontFamily: "Source Sans 3"
    fontSize: 14px
    fontWeight: 600
    lineHeight: 20px
    letterSpacing: 0.1px
  label-md:
    fontFamily: "Source Sans 3"
    fontSize: 12px
    fontWeight: 600
    lineHeight: 16px
    letterSpacing: 0.25px
  label-sm:
    fontFamily: "Source Sans 3"
    fontSize: 11px
    fontWeight: 600
    lineHeight: 16px
    letterSpacing: 0.3px
  mono-md:
    fontFamily: "JetBrains Mono"
    fontSize: 13px
    fontWeight: 500
    lineHeight: 18px
    letterSpacing: 0px
  mono-sm:
    fontFamily: "JetBrains Mono"
    fontSize: 12px
    fontWeight: 500
    lineHeight: 16px
    letterSpacing: 0px
```

## Layout & Spacing

Desktop screens use a **12-column Fixed-Max-Width Grid** (`1280px` max container with `32px` page margins) and an airy editorial rhythm: `24px`–`32px` internal card padding, `24px` section gaps, and `8px` base steps (`4px` half-step for micro-alignments).

- **Portal Shell:** Clean horizontal top navigation bar (`64px` height) with brand mark, primary links (`My Requests`, `Raise a Request`), and user identity menu.
- **Auth Shell:** Split-pane Sign In outside the portal shell—brand context and seeded environment guidance on the left, focused sign-in card on the right.

```yaml
spacing:
  gutter-xs: 4px
  gutter-sm: 8px
  gutter-md: 16px
  gutter-lg: 24px
  gutter-xl: 32px
  section: 40px
  page-margin: 32px
```

## Elevation & Depth

This system uses **Low-Contrast Outlines and Tonal Layering** with **zero drop shadows**. Hierarchy comes from stepping surfaces from `surface` (`#F9F8FB`) to `surface-container-lowest` (`#FFFFFF`) or `surface-container-low` (`#F4F1F8`), bounded by crisp `1px` `outline-variant` borders.

## Shapes

Modern tactile geometry balances crisp structure with approachable softness: `8px` corners (`DEFAULT`) on inputs and secondary controls, `12px` (`md`) on cards and tables, and `9999px` (`full`) pill corners on primary action buttons and status badges.

```yaml
rounded:
  sm: 6px
  DEFAULT: 8px
  md: 12px
  lg: 16px
  full: 9999px
```

## Motion & Micro-interaction

Motion is responsive and tactile. Buttons lift subtly on hover and compress gently on press (`160ms` spring-out curve), leading/trailing icons nudge on hover, and dynamic form panels or cards enter with a smooth `240ms` fade-and-rise. Honours `prefers-reduced-motion`.

```yaml
motion:
  state-change:
    duration: 150ms
    delay: 0ms
    timingFunction: cubic-bezier(0.2, 0, 0, 1)
  interactive-lift:
    duration: 160ms
    delay: 0ms
    timingFunction: cubic-bezier(0.22, 1, 0.36, 1)
  surface-enter:
    duration: 240ms
    delay: 0ms
    timingFunction: cubic-bezier(0.22, 1, 0.36, 1)
```

## Voice & Content Strategy

- **Tone:** Calm, direct, and helpful—written for busy employees and IT engineers. No marketing buzzwords.
- **Capitalisation:** Sentence case for headings, labels, and buttons (`Raise a request`, `Submit request`, `Sign in`).
- **Terminology:** Always use `Request` (never `Ticket` or `Issue` interchangeably), `Sub-category`, `Reference` (`IT-000001`), `Priority` (`Critical`, `High`, `Medium`, `Low`), and `Status` (`New`, `In Progress`, `Blocked / Waiting`, `Resolved`).
- **Timestamps & Numbers:** Use `tabular-nums` for `IT-000001` references, dates, and SLA countdowns.

## Components

Component implementations live as individual HTML sticker sheet files in
`components/`. Each file contains the canonical, styled HTML components with
`<!-- COMPONENT: name -->` comment markers. Read each file before use.

- **Badge** → `@components/badge.html` — `badge-numeric`, `badge-dot`
- **Button** → `@components/button.html` — `button-primary`, `button-icon`, `button-with-icon`
- **Card** → `@components/card.html` — `card-elevated`, `card-action`, `card-interactive`, `card-interactive-2`
- **Input Field** → `@components/input-field.html` — `input-field-text`, `input-field-icon`
- **Table** → `@components/table.html` — `table-standard`, `table-interactive`, `table-selectable`
