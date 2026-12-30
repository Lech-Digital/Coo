# Mochi — the other Play Console pages

Screenshots, graphics, store settings and the Data safety form. Names and descriptions are in `PLAY-LISTING.md`,
what's new per release in `releases/`.

## Screenshots and graphics

Phone images in seven languages (en-US, pl-PL, de-DE, fr-FR, nl-NL, it-IT, es-ES), rendered by
`python3 store-assets/_src/compose.py` (all languages, or the ones named) from the demo build's shots in
`raw/<language>/` (made with `-p:CooDemo=true`, 1.14.0, on an emulator, 2026-12-30: the made-up baby Lena, 7 weeks). The captions are in
`_src/captions.json`. Day shots: 16:57, a feed running since 16:50. Night shot: 03:38, a feed running since 03:32.

| Slot | File in `phone/<language>/` | Screen |
|---|---|---|
| 1 | `phone-1-timer.png` | Today, the breastfeeding timer running |
| 2 | `phone-2-log.png` | Log, a full day |
| 3 | `phone-3-night.png` | Today in night colours, a night feed |
| 4 | `phone-4-stats.png` | Stats, the average day |
| 5 | `phone-5-growth.png` | Growth chart (Stats → Growth chart): weight on the WHO percentiles, girls' standard |
| 6 | `phone-6-advisor.png` | Baby Advisor |

Uploaded to Play on 2026-12-30 with 1.15.0; slot 5 replaced the same evening. The older English-only set stays in `phone/phone-*.png` and `raw/s*.png`.

| Asset | File | Size | Notes |
|---|---|---|---|
| App icon | `icon-512.png` | 512 × 512 | `icon-options/u6-usagi-one-ear-happy.svg`: the bunny mochi on matcha |
| Feature graphic | `feature-graphic.png` | 1024 × 500 | The icon, the "mochi" wordmark and "Baby tracker for feeds, sleep, diapers & pumping" |
| Phone screenshots | `phone/<language>/phone-{1..6}-*.png` | 1080 × 1920 | Captioned, on the Washi background |

## Store Settings & Metadata

- **Application category:** Parenting (Primary). Alternative: Health & Fitness.
- **Tags (up to 5):**
  1. Baby tracker
  2. Breastfeeding
  3. Baby sleep
  4. Parenting
  5. Newborn
- **Target audience:** 18+ (Parents, caregivers). Mochi is intended for parents to record their infant's care; it is not directed at children.
- **Content rating questionnaire:**
  - Violence: No
  - Sexuality / Profanity: No
  - Controlled substances / Tobacco / Alcohol: No
  - User interaction / Social sharing: No public feeds or chat; private family sharing between invited caregivers only.
  - Shares user physical location: No
  - In-app digital purchases: Yes (Premium: monthly or yearly subscription, or a one-time lifetime purchase, through
    Google Play).
  - Result: PEGI 3 / Everyone.
- **Data safety declaration** (Play Console → App content → Data safety; checked against the privacy policy of
  27 October 2026 and the 1.8.0 code):
  - **Does your app collect or share any of the required user data types?** Yes.
  - **Is all of the user data collected by your app encrypted in transit?** Yes (HTTPS only).
  - **Do you provide a way for users to request that their data is deleted?** Yes: in the app (Settings → Account →
    Delete account) and on the web at `https://api.coo.lechdigital.nl/delete-account`.
  - **Shared with third parties:** none. Google's Gemini API processes Advisor questions, Tell Mochi text, voice
    recordings and health-record photos on Mochi's behalf; under Play's definitions that is a service provider, not
    sharing. Nothing goes to advertisers, analytics or data brokers.
  - Nothing is collected while signed out: the log stays on the phone (Android backup is off). Every type below is
    therefore **optional** ("users can choose whether this data is collected") and only collected after sign-in.

  | Data type (Play's category) | Collected | Ephemeral | Purposes | What it is in Mochi |
  |---|---|---|---|---|
  | Personal info → Name | Yes | No | App functionality, Account management | Google display name, shown to the family |
  | Personal info → Email address | Yes | No | App functionality, Account management | Google account email |
  | Personal info → User IDs | Yes | No | Account management | Google account identifier |
  | Health and fitness → Health info | Yes | No | App functionality | The shared care log: feeds, sleep, diapers, pumping, growth, medicines, temperatures, vaccinations, doctor visits, baths, tummy time, solid food and milestones |
  | Financial info → Purchase history | Yes | No | App functionality | Premium purchase, verified with Google Play |
  | Photos and videos → Photos | Yes | Yes | App functionality | Health from a photo: sent to Gemini to be read, not kept |
  | Audio → Voice or sound recordings | Yes | Yes | App functionality | Tell Mochi and the Advisor by voice: sent to Gemini to be written down, not kept |
  | App activity → Other user-generated content | Yes | Yes | App functionality | Tell Mochi text and Advisor questions: sent to Gemini, not kept |
  | App activity → App interactions | Yes | No | App functionality | Daily counts of Advisor questions, Tell Mochi uses and voice messages, for the daily limits |
  | Device or other IDs | Yes | No | App functionality, Account management | A random device identifier and the device's name, sent at sign-in to list the family's phones |

  Not collected: location, contacts, messages, files and docs, calendar, web browsing, app info and performance
  (no crash reporting or analytics), and no advertising ID.
- **Government apps:** No.
- **Health apps declaration:** A baby care log (feeds, sleep, growth, medicines and vitamins with reminders,
  temperatures, vaccinations, solid food and milestones). Not a medical device; it does not diagnose or treat. The
  Advisor gives general information and says so, with "call your doctor; in an emergency, call 112".
- **Ads:** No (strictly ad-free).
- **Privacy policy URL:** `https://lechdigital.nl/projects/mochi/privacy/`
