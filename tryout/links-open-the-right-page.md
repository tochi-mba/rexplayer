---
id: links-open-the-right-page
title: Every link the app opens goes where it says
status: untested
priority: 3
area: security
gear: [windows-pc]
session: desk-5min
todos: []
added: 2026-12-22
last_tested: ""
---

## Setup

- Online lookups turned on in Preferences, and a library with at least one well-known film.
- A default browser you can watch.

## Steps to try

1. Right-click the film and choose **Watch trailer**.
2. Open the film's page and press its trailer button.
3. Open About and follow **Website and help**.
4. With an update on offer, open its release page.

## What good looks like

- Each opens one https page in the browser: a video page for the trailer, this project's site, this repository's release.
- Nothing opens another program, a file, or a page on any other site.

## Edge cases to poke

- A film whose details have no trailer shows no trailer command at all.
- Turn online lookups off: the trailer command stays (it was saved) or goes, but never opens anything else.
