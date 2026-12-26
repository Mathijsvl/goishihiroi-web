# Reddit bot: the daily post

Every night just after midnight (Dutch time) a GitHub Action posts the new daily puzzle to the
subreddit: a picture of the board, the date, the size and difficulty, and a link to play it.
It pins the post in place of yesterday's and sorts its comments by new.

- The bot: [`tools/reddit-bot/post_daily.py`](../tools/reddit-bot/post_daily.py)
- The schedule: [`.github/workflows/reddit-daily.yml`](../.github/workflows/reddit-daily.yml)
- What it reads from the site: `GET /api/daily/today` (today's board; nothing about players,
  not counted in the statistics)

Nothing is posted until the steps below are done.

## 1. A Reddit account for the bot

Best a separate account, for example `GoishiHiroiBot`, so the posts don't come from you
personally. (Your own account works too.)

1. Make the account and log in with it.
2. Leave two-factor authentication **off** for this account: the bot logs in with its password.
3. In your subreddit, invite it as a moderator (Mod tools → Moderators → Invite) with the
   permission **Manage Posts & Comments**, and accept the invite with the bot account.
   Without this it still posts, but can't pin the post.

## 2. A Reddit app (API access)

Logged in as the bot:

1. Go to <https://www.reddit.com/prefs/apps> and click **create another app…**
2. Name: `Goishi Hiroi daily`. Type: **script**. Redirect uri: `http://localhost:8080`
   (not used, but required). Create it.
3. Write down the two codes:
   - the **client id**: the short code under "personal use script"
   - the **secret**

Reddit has become stricter about API access. If it asks you to register or request access
first, fill in their form: a personal, non-commercial bot that makes one post a day in your own
subreddit. That can take a few days.

## 3. Secrets in GitHub

In the repository: **Settings → Secrets and variables → Actions**.

Under **Secrets**, add:

| Name | Value |
|---|---|
| `REDDIT_CLIENT_ID` | the client id |
| `REDDIT_CLIENT_SECRET` | the secret |
| `REDDIT_USERNAME` | the bot's username, without `u/` |
| `REDDIT_PASSWORD` | the bot's password |

Under **Variables**, add `REDDIT_SUBREDDIT` with the subreddit's name, without `r/`.
As long as that variable isn't there, the action does nothing.

## 4. Try it

**Actions → Reddit daily post → Run workflow.**

- With **"Only make the picture"** ticked (the default), nothing is posted. The picture is
  under the run, at *Artifacts → daily-picture*.
- Untick it to post today's puzzle right away. Running it again the same day does nothing:
  the bot skips a day it has posted already.

After that it runs by itself every night.

## Good to know

- GitHub runs it at 22:05 and 23:05 UTC: one of the two is just after midnight in the
  Netherlands (summer or winter time), the other finds the day already posted. GitHub's
  schedule can be a few minutes to half an hour late on busy nights.
- In a public repository GitHub pauses scheduled actions after 60 days without any commits.
  It sends an e-mail first; a click on "Enable workflow" under Actions starts it again.
- To change the post's text or picture, edit `post_daily.py`. To see the result locally:
  ```powershell
  pip install -r tools/reddit-bot/requirements.txt
  python tools/reddit-bot/post_daily.py --dry-run --out "$PWD\daily.png"
  ```
