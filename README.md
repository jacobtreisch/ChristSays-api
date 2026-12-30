# Christ Says API

The backend for Christ Says: a free app built around the words of Jesus.
ASP.NET Core 10 minimal API, PostgreSQL, Dapper, DbUp migrations. Same shape as the Trope Shelf API.

It has three features:

- **Red Letter Daily.** One saying of Jesus each day, with a short reflection and a one-line prayer.
- **Ask the Gospels.** Type what's on your mind and get back the words of Jesus that speak to it. This uses
  Postgres full-text search plus 22 hand-picked topics. No AI service and nothing that costs money.
- **Prayer journal.** Prayers you're carrying, "I prayed for this", answered prayers with a note, a daily streak,
  and saved verses.

This is a first testable version, not a store release. See "Before a real release" at the end.

## What's in here

| Path | What it is |
| --- | --- |
| `src/ChristSays.Api` | The HTTP API (`/api/v1/...`), sign-in, and the background Bible import |
| `src/ChristSays.Core` | Everything else: database access, the Bible importer, Ask, prayers, email |
| `src/ChristSays.Core/Data/Migrations` | SQL migrations, run automatically at startup |
| `src/ChristSays.Core/Content/daily-sayings.json` | The 366 daily sayings (a full year), each with a reflection and a prayer |
| `src/ChristSays.Core/Content/topics.json` | The 22 Ask the Gospels topics (anxiety, grief, money...) with their passages |
| `tests/ChristSays.Tests` | Unit tests, plus API tests that run against a real Postgres database |
| `sql/create-database-and-user.sql` | One-time script to add the database and login on the shared Postgres server |
| `Dockerfile` | What Coolify builds |

## The Bible text

**Translation:** the World English Bible (WEB), the "engwebp" edition published by eBible.org
(https://ebible.org/Scriptures/engwebp_usfm.zip). The WEB is in the public domain, so the app can show,
search and share it freely with no license fee and no permission needed. eBible.org asks that changed copies
not be called the World English Bible; the app shows the text unchanged, and credits it as
"World English Bible" in the app's About screen.

**How it gets into the database.** The text isn't in this repo. The first time the API starts on an empty
database, it downloads that zip, reads the USFM files and loads all 31,000+ verses in one
transaction. This takes under a minute. Until it's done, the daily saying and Ask answer
"still loading, try again in a minute". If the download fails it tries again after 30 seconds, then a minute,
and so on up to an hour. Every attempt is logged in the `BibleImports` table.

The words of Jesus are the red-letter markup (`\wj`) in the WEB's own files, so the red letters come from the
translators' edition, not from us. Each verse keeps its text in black and red runs for the app, and the red part
on its own for search.

To load it from a file instead (for example if the server can't reach ebible.org), copy the zip next to the API
and set `Bible__SourceUrl=/path/to/engwebp_usfm.zip`. An admin can reload it any time with
`POST /api/v1/admin/bible/import`.

**The daily reflections and prayers** in `daily-sayings.json` and the topic headings in `topics.json` were
written for this app (by Claude). They're original text, not taken from any book or website, so there's nothing
to license. Read them over before release; change or add to them freely.

## 1. Create the database (once)

Christ Says uses the Postgres server you already run, with its own database and login.

Run `sql/create-database-and-user.sql` once as the `postgres` superuser (psql, TablePlus or pgAdmin), with a
new random password in place of `CHANGE_ME_to_a_long_random_password`. Don't commit it. That creates the login
`christsays_app` and the database `christsays`, owned by that login and nothing else.

The API adds its own tables at startup. Emails compare without caring about case (`citext`); the first migration
adds that extension, which a database owner is allowed to do.

## 2. Migrations

You don't need to run them by hand. Every time the API starts it applies any new scripts in
`src/ChristSays.Core/Data/Migrations` (DbUp keeps track in a `SchemaVersions` table).

To run them without starting the API:

```bash
ConnectionStrings__ChristSays="Host=YOUR_DB_HOST;Port=5432;Database=christsays;Username=christsays_app;Password=..." \
Jwt__SigningKey="any-32-plus-character-string-for-this-run" \
dotnet run --project src/ChristSays.Api -- --migrate-only
```

New migrations go in the same folder as `0002_something.sql` and so on. Never edit one that has already run.

## 3. Deploy on Coolify

1. New resource, pick the `ChristSays-api` GitHub repo, build pack **Dockerfile**, Dockerfile path `/Dockerfile`.
2. Port: **8080**. Health check path: `/health`.
3. Domain: `https://api.christsays.com`. Coolify gets the HTTPS certificate once DNS points at the server.
4. Add the environment variables below, then deploy.
5. Check https://api.christsays.com/health returns `{"status":"ok"}`, then
   https://api.christsays.com/api/v1/bible/status shows `"loaded": true` about a minute later.

**DNS:** where christsays.com's DNS is hosted, add an **A record** for `api` pointing at `152.53.168.16`.

### Environment variables

Required:

| Variable | Value |
| --- | --- |
| `ConnectionStrings__ChristSays` | `Host=HOST;Port=5432;Database=christsays;Username=christsays_app;Password=...` (HOST is the shared Postgres server's internal host name in Coolify, the part between `@` and `:5432` in its "Postgres URL (internal)") |
| `Jwt__SigningKey` | A random secret, at least 32 characters. For example `openssl rand -base64 48`. Use a new one, not Trope Shelf's. Changing it signs everyone out. |
| `App__PublicBaseUrl` | `https://api.christsays.com`. Used in the verification email link. |

For email (skip these and emails are written to the log instead, which is fine for testing):

| Variable | Value |
| --- | --- |
| `Email__SmtpHost` | `smtp.resend.com` |
| `Email__SmtpPort` | `465` |
| `Email__SmtpUser` | `resend` |
| `Email__SmtpPassword` | Your Resend API key |
| `Email__FromAddress` | `noreply@notify.christsays.com` (the default) |

For Google and Apple sign-in (skip and those buttons say "isn't set up on the server yet"):

| Variable | Value |
| --- | --- |
| `Google__ClientIds` | Comma-separated OAuth client ids that may sign in: the iOS, Android and web client ids |
| `Apple__ClientIds` | Default `com.christsays,host.exp.Exponent`. The second lets Apple sign-in work from Expo Go; remove it before release. |

Optional:

| Variable | Default | What it does |
| --- | --- | --- |
| `Bible__AutoImport` | `true` | Load the Bible text at first start |
| `Bible__SourceUrl` | the eBible.org engwebp zip | Where to load it from: a URL or a file path |
| `App__RequireVerifiedEmail` | `false` | `true` blocks email/password sign-in until the email is confirmed |
| `App__EnableDocs` | `false` | `true` serves API docs at `/docs` and `/openapi/v1.json` |
| `App__ModerationEmail` | empty | Where to email when a prayer wall post is reported. Needs the email settings above. |
| `Jwt__AccessTokenMinutes` / `Jwt__RefreshTokenDays` | `60` / `90` | Token lifetimes |

For errors and logs in PostHog (skip and nothing is sent):

| Variable | Value |
| --- | --- |
| `PostHog__ApiKey` | The PostHog project token (starts with `phc_`), from PostHog > Settings > Project |
| `PostHog__Host` | `https://us.i.posthog.com` for a US project (the default) or `https://eu.i.posthog.com` for an EU project |

With the key set, the API sends:

- Every error log entry that has an exception, as a PostHog exception (Error tracking), tagged `app = christsays`,
  with the HTTP method, the route pattern (like `/api/v1/prayers/{id}`, never the query) and the signed-in user's
  id. Anything shaped like an email address is masked.
- Logs at Information and above (Warning and above for ASP.NET itself) to PostHog Logs over OpenTelemetry, as
  service `christsays-api`. The email sender's log entries are left out because they can hold addresses and codes.

It never sends emails, names, prayer text, prayer wall posts or journal entries. In PostHog, turn on Error tracking
(exception autocapture) so the exceptions show up.

For the update prompt in the app (skip and the app never asks anyone to update). Same names as Trope Shelf:

| Variable | Example | What it does |
| --- | --- | --- |
| `App__LatestIosVersion` | `1.1.0` | The newest iPhone version people can get. Anyone on an older version sees an "Update available" pop-up they can close. |
| `App__MinimumIosVersion` | `1.0.0` | The oldest iPhone version that still works. Anyone older gets a full-screen "Please update" page with only a button to the store. |
| `App__IosStoreUrl` | `https://apps.apple.com/app/id1234567890` | Where the Update button goes. The number is the Apple ID in App Store Connect > the app > App Information. While the app is only on TestFlight, its public TestFlight link works too. Empty opens the App Store app. |
| `App__LatestAndroidVersion` | `1.1.0` | The same for Android |
| `App__MinimumAndroidVersion` | `1.0.0` | The same for Android |
| `App__AndroidStoreUrl` | `https://play.google.com/store/apps/details?id=com.christsays` | The same for Android. Empty uses the Play Store page for `com.christsays`. |

The versions are the app's version (`version` in the mobile repo's `app.config.ts`, the "1.1.0" people see in the
store), not the build number. A value that isn't plain numbers and dots (a typo) is ignored, so a mistake shows no
prompt rather than locking people out, and a minimum above the latest counts as the latest. Change them in Coolify
and restart the API; no new app build is needed (phones may keep the old answer for up to 5 minutes). Set the
latest version once it's live in the store, not when you upload it, or people get sent to a store page that still
has the old one.

### Make yourself an admin

Sign up in the app, then run on the database:

```sql
UPDATE Users SET IsAdmin = true WHERE EmailNormalized = 'your-email@example.com';
```

Sign out and back in. The admin endpoints are `POST /api/v1/admin/bible/import` and the prayer wall ones below.

### The prayer wall and reports

People post short prayer requests (with their first name, or anonymously) and others tap "Praying". There are
no comments. Apple requires a way to report posts and block people in any app where people post, and expects
reports to be acted on within a day, so:

- A post is checked before it goes up: no links, no phone numbers, no swearing (`WallFilter.cs` has the word list),
  at most 500 characters and 5 posts a day per person.
- Reporting a post hides it from the person who reported it straight away, and from everyone once 3 people report it.
- Blocking someone hides their posts from you and yours from them. People can undo a block from their profile.
- With `App__ModerationEmail` set, each report sends you an email.
- As an admin, `GET /api/v1/admin/wall/reports` lists reported posts you haven't reviewed. Then
  `POST /api/v1/admin/wall/{postId}/keep` puts it back for good, or `POST /api/v1/admin/wall/{postId}/remove` takes it down.

## 4. Things you need to set up yourself

None of these are created for you. All are free except the Apple Developer account, which you already need to
ship any iPhone app.

**Resend (email)**
1. In resend.com, add the domain `notify.christsays.com` and add the DNS records Resend shows (SPF, DKIM, and optionally DMARC).
2. Once it shows Verified, create an API key with sending access and put it in `Email__SmtpPassword`.
3. The free plan covers 3,000 emails a month, plenty for sign-up and password emails.

**Google sign-in**
1. In Google Cloud Console, in a new project or Trope Shelf's, set up the OAuth consent screen (External, testing mode is fine; add yourself as a test user).
2. Create OAuth client ids:
   - **Web application** (the app needs this one as `webClientId` to get an ID token).
   - **iOS**, bundle id `com.christsays`.
   - **Android**, package `com.christsays`, with the SHA-1 of your signing key (`eas credentials` shows it).
3. Put all three ids, comma separated, in `Google__ClientIds`, and the matching ones in the app's `.env` (see the app README).
4. Google sign-in needs a development build of the app; it can't run in Expo Go.

**Apple sign-in**
1. In Certificates, Identifiers & Profiles, create the App ID `com.christsays` with "Sign in with Apple" turned on.
2. Nothing else is needed on the server: it checks Apple's public keys and that the token was issued for `com.christsays` (or Expo Go while testing).

## API overview

All under `/api/v1`. The daily saying, Ask and the reader work without an account; prayers and saved verses need one.

| Endpoint | What it does |
| --- | --- |
| `GET /daily?date=2026-12-25` | That day's saying (passage with red-letter runs, title, reflection, prayer). Defaults to today in UTC; the app sends the phone's date. |
| `GET /daily/recent?date=&days=7` | The sayings of the days before |
| `GET /ask?q=...&topic=...` | Topic passages first, then more words of Jesus found by full-text search |
| `GET /ask/topics` | The 22 topics for the chips under the search box |
| `GET /bible/books`, `GET /bible/{book}/{chapter}`, `GET /bible/status` | The reader (`/bible/john/14`) and whether the text is loaded |
| `GET/POST /prayers`, `GET/PATCH/DELETE /prayers/{id}` | The prayer journal (`?status=praying\|answered\|all`) |
| `POST /prayers/{id}/prayed`, `POST /prayers/{id}/answered` | "I prayed for this" (counts for the streak) and answered or not, with a note |
| `GET /me/stats?date=`, `POST /me/checkin` | Streak, last seven days, counts; "I prayed today" without a particular prayer |
| `GET /saved`, `GET /saved/ids`, `PUT/DELETE /saved/{verseId}` | Saved verses |
| `GET /app-version` | `{ ios: { latestVersion, minimumVersion, storeUrl }, android: { ... } }` for the update prompt, each null when not set |
| `/auth/...`, `GET/PATCH/DELETE /me` | Sign-in, exactly as in Trope Shelf |

**Streak days.** The app sends the phone's own date (`yyyy-MM-dd`), so a prayer at 11 PM counts for that day
wherever the person lives. The server only accepts a date within a day of its own, so a streak can't be filled
in for past days. A streak lasts until the end of today: if you prayed yesterday and haven't yet today, it still
shows.

**Ask the Gospels.** The question's words are matched to a topic (each word counts once per topic, so "worried
about money and rent" is Money, not Anxiety). The topic's hand-picked passages come first, then up to 8 more
verses of Jesus's words from a Postgres full-text search, Gospels ranked a little higher. Only the letters a-z
reach the search query, so nothing typed can break it.

**Daily saying.** Day 1 is 2026-01-01 and each day takes the next of the 366 sayings, round and round. Add sayings
to the JSON file and the cycle gets longer; everyone sees the same one on the same day.

## Running it on your machine

```bash
# Postgres in Docker, local testing only
docker run -d --name pg -e POSTGRES_PASSWORD=Local_Only_123 -e POSTGRES_DB=christsays -p 5432:5432 postgres:17-alpine

export ConnectionStrings__ChristSays='Host=localhost;Port=5432;Database=christsays;Username=postgres;Password=Local_Only_123'
export Jwt__SigningKey='local-only-signing-key-0123456789abcdef'
export App__EnableDocs=true
dotnet run --project src/ChristSays.Api   # listens on http://0.0.0.0:5080, loads the Bible in the background
```

Then open http://localhost:5080/docs.

Tests:

```bash
dotnet test                                   # unit tests; API tests are skipped
# also runs the API tests against an empty test database: docker exec pg createdb -U postgres christsaystest
CHRISTSAYS_TEST_DB='Host=localhost;Port=5432;Database=christsaystest;Username=postgres;Password=Local_Only_123' dotnet test
```

The API tests load two small chapters from a built-in fixture, so they don't need the internet.

## Before a real release

- Read over the 366 reflections and prayers, and the topic passages.
- Remove `host.exp.Exponent` from `Apple__ClientIds`.
- Decide whether to require email verification (`App__RequireVerifiedEmail`).
- A privacy policy page (stores need one; the API already supports `DELETE /api/v1/me`). Prayers are private to
  each account and never shown to anyone else.
- With PostHog on, the privacy policy also needs to say that error reports and server logs go to PostHog, linked to
  the account's internal id.
