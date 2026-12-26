"""
Posts the daily puzzle to the subreddit: a picture of today's board, the date, the size and
how hard it is, and the link to play. Run by .github/workflows/reddit-daily.yml just after
midnight Dutch time; see docs/reddit-bot.md for the Reddit app and the secrets it needs.

    python post_daily.py              posts today's puzzle (once: skips a day already posted)
    python post_daily.py --dry-run    only makes the picture and prints the post

Settings come from environment variables:
    REDDIT_CLIENT_ID, REDDIT_CLIENT_SECRET, REDDIT_USERNAME, REDDIT_PASSWORD   the bot's login
    REDDIT_SUBREDDIT   without "r/"
    SITE               optional, default https://www.goishihiroi.com
    CHROME             optional, path to Chrome or Chromium for the picture
"""

import argparse
import datetime as dt
import html
import json
import os
import shutil
import subprocess
import sys
import tempfile
import urllib.request
from pathlib import Path

SITE = os.environ.get("SITE", "https://www.goishihiroi.com").rstrip("/")


def today_puzzle() -> dict:
    """Today's board from the site: {date, size, label, stones: [[x, y]], special}."""
    request = urllib.request.Request(f"{SITE}/api/daily/today", headers={"Accept": "application/json", "User-Agent": "goishihiroi-reddit-bot"})
    with urllib.request.urlopen(request, timeout=30) as response:
        return json.load(response)


def long_date(iso: str) -> str:
    day = dt.date.fromisoformat(iso)
    return f"{day:%A} {day.day} {day:%B}"  # Saturday 27 December


def title_for(puzzle: dict) -> str:
    parts = ["Daily puzzle", long_date(puzzle["date"]), f'{puzzle["size"]} × {puzzle["size"]}']
    if puzzle.get("label"):
        parts.append(puzzle["label"])
    special = puzzle.get("special")
    if special:
        parts.append(f'{special["name"]} {special["kanji"]}')
    return " · ".join(parts)


def body_for(puzzle: dict, with_image: bool) -> str:
    link = f'{SITE}/daily/{puzzle["date"]}'
    special = puzzle.get("special")
    lines = [f"**[Play today's puzzle]({link})**", ""]
    if special:
        lines += [special["note"], ""]
    if with_image:
        lines += ["{board}", ""]
    lines += [
        "Pick up every stone in one path: up, down, left or right to the next stone, "
        "turning corners as you like, but never back the way you came.",
        "",
        "Share your result in the comments (the share button on the result card copies it). "
        "Anything about the solution goes in spoiler tags: `>!like this!<`",
    ]
    return "\n".join(lines)


# ---------------------------------------------------------------- the picture

def board_html(puzzle: dict) -> str:
    """A 1080 × 1080 picture: the date and puzzle above, the board with its stones, the address below."""
    n = puzzle["size"]
    board = 760                      # the wooden board, px
    margin = board / (n + 1)         # space from the edge to the first line, as on a real board
    cell = (board - 2 * margin) / (n - 1)
    lines = "".join(
        f'<path d="M{margin + i * cell:.1f} {margin:.1f}V{board - margin:.1f}M{margin:.1f} {margin + i * cell:.1f}H{board - margin:.1f}"/>'
        for i in range(n))
    r = cell * 0.43
    stones = "".join(
        f'<ellipse cx="{margin + x * cell + r * .08:.1f}" cy="{margin + y * cell + r * .16:.1f}" rx="{r * .98:.1f}" ry="{r * .94:.1f}" class="shadow"/>'
        f'<circle cx="{margin + x * cell:.1f}" cy="{margin + y * cell:.1f}" r="{r:.1f}" fill="url(#stone)"/>'
        for x, y in puzzle["stones"])
    meta = f'{n} × {n}' + (f' · {puzzle["label"]}' if puzzle.get("label") else "")
    special = puzzle.get("special")
    seal = f'<div class="seal">{html.escape(special["kanji"])}</div>' if special else ""
    return f"""<!DOCTYPE html><html><head><meta charset="utf-8"><style>
  html, body {{ margin: 0; background: #f1ebdf; }}
  .card {{ position: relative; width: 1080px; height: 1080px; box-sizing: border-box; padding: 64px 160px 0; color: #1d1b18; }}
  .top {{ display: flex; align-items: baseline; justify-content: space-between; border-bottom: 2px solid #1d1b18; padding-bottom: 18px; }}
  .jp {{ font: 400 44px/1 "Yu Mincho", "Noto Serif CJK JP", "Noto Serif JP", serif; letter-spacing: .08em; }}
  .date {{ font: 400 30px/1.2 "Yu Mincho", "Noto Serif CJK JP", Georgia, serif; text-align: right; }}
  .meta {{ margin: 8px 0 0; font: 400 22px/1 "Segoe UI", "Noto Sans", "DejaVu Sans", sans-serif; color: #c0392b; letter-spacing: .14em; text-transform: uppercase; text-align: right; }}
  svg {{ display: block; margin: 40px auto 0; filter: drop-shadow(10px 14px 0 rgba(60, 35, 5, .16)); }}
  .shadow {{ fill: #3c2305; opacity: .33; }}
  .foot {{ position: absolute; left: 0; right: 0; bottom: 50px; text-align: center; font: 400 24px/1 "Segoe UI", "Noto Sans", "DejaVu Sans", sans-serif; color: #5f574c; letter-spacing: .04em; }}
  .left {{ display: flex; align-items: center; gap: 22px; }}
  .seal {{ width: 58px; height: 58px; display: grid; place-items: center; border-radius: 6px;
           background: #c0392b; color: #f7efe2; font: 400 38px/1 "Yu Mincho", "Noto Serif CJK JP", serif; transform: rotate(-7deg); }}
</style></head><body><div class="card">
  <div class="top"><div class="left"><span class="jp">碁石拾い</span>{seal}</div><div><div class="date">{html.escape(long_date(puzzle["date"]))}</div><p class="meta">{html.escape(meta)}</p></div></div>
  <svg width="{board}" height="{board}" viewBox="0 0 {board} {board}" xmlns="http://www.w3.org/2000/svg">
    <defs>
      <linearGradient id="wood" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#e6c07f"/><stop offset=".55" stop-color="#dcb36f"/><stop offset="1" stop-color="#cfa25e"/></linearGradient>
      <radialGradient id="stone" cx=".36" cy=".32" r=".75"><stop offset="0" stop-color="#6b6a66"/><stop offset=".42" stop-color="#232220"/><stop offset="1" stop-color="#080807"/></radialGradient>
    </defs>
    <rect width="{board}" height="{board}" fill="url(#wood)"/>
    <g stroke="#3b2a14" stroke-opacity=".7" stroke-width="2.2">{lines}</g>
    {stones}
  </svg>
  <div class="foot">goishihiroi.com/daily</div>
</div></body></html>"""


def find_chrome() -> str:
    candidates = [os.environ.get("CHROME"), "google-chrome", "chromium", "chromium-browser",
                  r"C:\Program Files\Google\Chrome\Application\chrome.exe",
                  r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"]
    for c in candidates:
        if c and (shutil.which(c) or Path(c).exists()):
            return shutil.which(c) or c
    sys.exit("Chrome or Chromium is needed to draw the board (set CHROME to its path).")


def draw_board(puzzle: dict, out: Path) -> Path:
    page = out.with_suffix(".html")
    page.write_text(board_html(puzzle), encoding="utf-8")
    subprocess.run([find_chrome(), "--headless=new", "--disable-gpu", "--no-sandbox", "--hide-scrollbars",
                    "--window-size=1080,1080", f"--screenshot={out}", page.resolve().as_uri()],
                   check=True, capture_output=True, timeout=120)
    return out


# ---------------------------------------------------------------- posting

def reddit():
    import praw  # only needed when actually posting
    user = os.environ["REDDIT_USERNAME"]
    return praw.Reddit(
        client_id=os.environ["REDDIT_CLIENT_ID"],
        client_secret=os.environ["REDDIT_CLIENT_SECRET"],
        username=user,
        password=os.environ["REDDIT_PASSWORD"],
        user_agent=f"goishihiroi-daily/1.0 (by u/{user})",
    )


def already_posted(r, subreddit: str, title: str) -> bool:
    """The bot posted this day already (a rerun, or both of the night's runs found the same day)."""
    for post in r.user.me().submissions.new(limit=15):
        if post.subreddit.display_name.lower() == subreddit.lower() and post.title == title:
            return True
    return False


def post(puzzle: dict, picture: Path) -> None:
    from praw.models import InlineImage
    subreddit_name = os.environ["REDDIT_SUBREDDIT"].removeprefix("r/")
    r = reddit()
    title = title_for(puzzle)
    if already_posted(r, subreddit_name, title):
        print(f"Already posted: {title}")
        return

    subreddit = r.subreddit(subreddit_name)
    submission = subreddit.submit(
        title,
        selftext=body_for(puzzle, with_image=True),
        inline_media={"board": InlineImage(path=str(picture), caption="Today's board")},
    )
    print(f"Posted: {title}\nhttps://www.reddit.com{submission.permalink}")

    # Pinned at the top in place of yesterday's (needs the bot to be a moderator; skipped if not).
    try:
        for old in subreddit.hot(limit=2):
            if old.stickied and old.author and old.author.name == r.user.me().name and old.id != submission.id:
                old.mod.sticky(state=False)
        submission.mod.sticky(state=True, bottom=False)
        submission.mod.suggested_sort("new")
    except Exception as error:  # not a moderator: the post is there, just not pinned
        print(f"Couldn't pin the post: {error}")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--dry-run", action="store_true", help="make the picture and print the post, but don't post")
    parser.add_argument("--out", default=None, help="where to save the picture (default: a temporary folder)")
    args = parser.parse_args()

    puzzle = today_puzzle()
    folder = Path(args.out).parent if args.out else Path(tempfile.mkdtemp())
    picture = draw_board(puzzle, Path(args.out) if args.out else folder / f'daily-{puzzle["date"]}.png')

    if args.dry_run:
        print(title_for(puzzle))
        print()
        print(body_for(puzzle, with_image=True))
        print(f"\nPicture: {picture}")
        return
    post(puzzle, picture)


if __name__ == "__main__":
    main()
