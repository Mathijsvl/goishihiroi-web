/*
 * Goishi Hiroi: texts in English and Dutch.
 *
 * The language follows the browser (Dutch, otherwise English), unless the player
 * picks one in the settings ("gh.lang" in localStorage). English is also the fallback for any
 * text a language doesn't have.
 *
 * In the page: data-i18n="key" sets the text, data-i18n-html="key" sets markup (only for our own
 * texts here, never for anything a player typed), data-i18n-aria / -title / -href set those
 * attributes. In the script: i18n.t('key', { n: 3 }). A text is a string with {placeholders},
 * or a function when it needs grammar (plurals).
 */
(() => {
  'use strict';

  const STRINGS = {
    en: {
      'tagline': 'Pick up every stone.<br>Never turn back.',
      'ctl.restart': 'Restart', 'ctl.levels': 'Levels', 'ctl.hint': 'Hint', 'ctl.daily': 'Daily', 'ctl.rules': 'How to play',
      'board': 'Game board', 'controls': 'Game controls',
      'install': 'Install as an app',
      'close': 'Close',
      'levels.title': 'Levels', 'levels.series': 'Level series',
      'levels.summary': '{done} of {total} cleared',
      'rules.title': 'How to play',
      'rules.sub': 'Goishi Hiroi means “picking up go stones”.',
      'rules.1': 'Start on <em>any</em> stone. It is picked up.',
      'rules.2': 'Move up, down, left or right to the <em>next</em> stone in that line and pick it up. You can’t jump over a stone.',
      'rules.3': 'Go straight on or turn a corner, but never turn back the way you came.',
      'rules.4': 'Clear the board to finish the level.',
      'rules.keys': 'Tap a stone, or use the arrow keys once you’ve started.',
      'settings': 'Settings', 'sound': 'Sound & vibration', 'on': 'On', 'off': 'Off',
      'theme': 'Theme', 'auto': 'Auto', 'light': 'Light', 'dark': 'Dark', 'language': 'Language',
      'feedback': 'Send feedback', 'privacy': 'Privacy', 'about': 'About the game', 'about.href': '/how-to-play',
      'ios.1': 'Tap the <b>Share</b> button in Safari.', 'ios.2': 'Choose <b>Add to Home Screen</b>.',
      'home': 'Home', 'done': 'Done', 'back': 'Back',
      'home.continue': 'Continue', 'home.start': 'Start playing', 'home.allDone': 'All levels cleared',
      'home.earlier': 'Earlier puzzles', 'home.playEarlier': 'Play an earlier puzzle',
      'home.new': 'New', 'home.solved': '✓ Solved', 'home.streak': '🔥 {n} days', 'home.solvedToday': 'Well done. A new puzzle arrives {when}.',
      'next.midnight': 'at midnight', 'next.at': 'at {time}', 'next.tomorrow': 'tomorrow at {time}',

      'transfer.send': 'Move progress to another device',
      'transfer.receive': 'I have a code',
      'transfer.sendHelp': 'On your other device, open How to play → “I have a code” and enter:',
      'transfer.note': 'Works once, for 10 minutes.',
      'transfer.link': 'Send as a link', 'transfer.linkCopied': 'Link copied',
      'transfer.linkText': 'My Goishi Hiroi progress: open this on the other device',
      'transfer.enter': 'Your code',
      'transfer.load': 'Load',
      'transfer.loading': 'Loading…',
      'transfer.done': ({ levels, daily }) => `Done. This device now has ${levels} ${levels === 1 ? 'level' : 'levels'} and ${daily} daily ${daily === 1 ? 'puzzle' : 'puzzles'}.`,
      'transfer.bad': 'That code doesn’t work. It may have expired or been used already.',
      'transfer.tooMany': 'Too many tries. Wait a minute and try again.',

      'hint.begin': 'Tap any stone to begin.',
      'hint.offer': 'Stuck? A hint shows a good first stone.',
      'hint.startHere': 'Start on the marked stone.',
      'hint.noTurnBack': 'You can’t turn back.',
      'hint.noStone': 'No stone that way.',
      'hint.diagonal': 'Only straight lines, no diagonals.',
      'hint.turnBack': 'You can’t turn back the way you came.',
      'hint.jump': 'You can’t jump over a stone.',
      'stones.left': ({ n }) => `<b>${n}</b> ${n === 1 ? 'stone' : 'stones'} left`,
      'stones.done': 'All stones picked',

      'level': 'Level', 'tutorial': 'Tutorial', 'today': 'Today', 'daily': 'Daily',
      'calendar': 'Calendar', 'allLevels': 'All levels',
      'title.level': 'Level {n} · Goishi Hiroi', 'title.tutorial': 'Tutorial {n} · Goishi Hiroi',
      'title.daily': 'Daily puzzle, {date} · Goishi Hiroi',
      'loadFailed': 'That level couldn’t be loaded.',
      'offline': 'Couldn’t reach the server. Refresh to try again.',

      'stuck.title': 'No way forward',
      'stuck.text': ({ n }) => `${n} ${n === 1 ? 'stone remains' : 'stones remain'}. Try the level again.`,
      'verdict.ofTutorial': 'Tutorial {n} of {total}.',
      'verdict.ofLevel': 'Level {n} of {total}.',
      'verdict.tutorialDone': 'You know the rules. From here on, the levels slowly get harder.',
      'verdict.boardGrows': 'Next, the board grows to {n} × {n}.',
      'verdict.last': 'You’ve cleared all {n} levels. More are on the way.',
      'v.last': 'Every stone gathered', 'v.tutorialDone': 'Tutorial complete', 'v.gotIt': 'Got it', 'v.cleared': 'Cleared',
      'unsaved.title': 'Not saved yet',
      'unsaved.text': 'Your solution couldn’t reach the server. Check your connection.',
      'action.next': 'Next level', 'action.restart': 'Restart level', 'action.retry': 'Try again',
      'action.today': 'Today’s puzzle',
      'action.backTutorial': 'Back to tutorial {n}', 'action.backLevel': 'Back to level {n}',

      'daily.notYet': 'That daily puzzle isn’t out yet.', 'daily.unknown': 'There’s no daily puzzle for that day.',
      'daily.title': 'Daily puzzle',
      'cal.prev': 'Previous month', 'cal.next': 'Next month',
      'cal.play': 'Play', 'cal.again': 'Play again', 'cal.today': 'Play today’s puzzle',
      'cal.solved': 'solved', 'cal.none': 'No puzzle on this day yet.',
      'cal.count': ({ solved, total }) => `${solved} of ${total} solved`,
      'daily.doneToday': 'Today’s puzzle is done. A new one arrives {when}.',
      'daily.doneDay': 'The puzzle of {date}.',
      'daily.streak': ({ n }) => `${n} days in a row.`,
      'daily.streakShort': ({ n }) => `${n} days in a row`,
      'daily.making': 'Today’s puzzle is being made. Try again in a minute.',
      'standing.faster': 'Faster than {p}% of the players who solved it.',
      'standing.hinted': 'Solved with a hint, so this time isn’t compared with others.',
      'standing.first': 'You’re the first to solve it.',
      'standing.early': 'You’re one of the first {n} to solve it.',
      'share': 'Share result', 'shared': 'Copied. Paste it anywhere.',
      'share.head': 'Goishi Hiroi · {date}',
      'share.faster': 'faster than {p}%', 'share.hinted': 'with a hint',
      'share.streak': ({ n }) => `🔥 ${n} days`,

      'aria.level': ({ tutorial, n }) => `${tutorial ? 'Tutorial' : 'Level'} ${n}`,
      'aria.cleared': ', cleared', 'aria.locked': ', locked', 'aria.solved': ', solved',
      'aria.today': 'Today, ', 'aria.size': '{n} by {n}',
      'aria.stone': 'Stone at column {x}, row {y}',
      'mail.playing': 'Playing',

      'diff.Easy': 'Easy', 'diff.Medium': 'Medium', 'diff.Hard': 'Hard', 'diff.Expert': 'Expert', 'diff.Master': 'Master', 'diff.Tutorial': 'Tutorial',
    },

    nl: {
      'tagline': 'Pak elke steen op.<br>Ga nooit terug.',
      'ctl.restart': 'Opnieuw', 'ctl.levels': 'Levels', 'ctl.hint': 'Hint', 'ctl.daily': 'Dagpuzzel', 'ctl.rules': 'Spelregels',
      'board': 'Speelbord', 'controls': 'Spelknoppen',
      'install': 'Installeren als app',
      'close': 'Sluiten',
      'levels.title': 'Levels', 'levels.series': 'Levelreeksen',
      'levels.summary': '{done} van {total} gehaald',
      'rules.title': 'Spelregels',
      'rules.sub': 'Goishi Hiroi betekent “go-stenen oprapen”.',
      'rules.1': 'Begin op <em>een willekeurige</em> steen. Die wordt opgepakt.',
      'rules.2': 'Ga omhoog, omlaag, naar links of naar rechts naar de <em>eerstvolgende</em> steen op die lijn en pak hem op. Je kunt niet over een steen springen.',
      'rules.3': 'Ga rechtdoor of sla een hoek om, maar ga nooit terug zoals je kwam.',
      'rules.4': 'Maak het bord leeg om het level te halen.',
      'rules.keys': 'Tik op een steen, of gebruik de pijltjestoetsen zodra je bent begonnen.',
      'settings': 'Instellingen', 'sound': 'Geluid & trillen', 'on': 'Aan', 'off': 'Uit',
      'theme': 'Thema', 'auto': 'Auto', 'light': 'Licht', 'dark': 'Donker', 'language': 'Taal',
      'feedback': 'Feedback sturen', 'privacy': 'Privacy', 'about': 'Over het spel', 'about.href': '/nl/spelregels',
      'ios.1': 'Tik in Safari op de knop <b>Deel</b>.', 'ios.2': 'Kies <b>Zet op beginscherm</b>.',
      'home': 'Beginscherm', 'done': 'Klaar', 'back': 'Terug',
      'home.continue': 'Verder spelen', 'home.start': 'Begin met spelen', 'home.allDone': 'Alle levels gehaald',
      'home.earlier': 'Eerdere puzzels', 'home.playEarlier': 'Speel een eerdere puzzel',
      'home.new': 'Nieuw', 'home.solved': '✓ Opgelost', 'home.streak': '🔥 {n} dagen', 'home.solvedToday': 'Goed gedaan. De volgende puzzel komt {when}.',
      'next.midnight': 'om middernacht', 'next.at': 'om {time}', 'next.tomorrow': 'morgen om {time}',

      'transfer.send': 'Voortgang naar een ander apparaat',
      'transfer.receive': 'Ik heb een code',
      'transfer.sendHelp': 'Open op je andere apparaat Spelregels → “Ik heb een code” en vul in:',
      'transfer.note': 'Werkt één keer, 10 minuten lang.',
      'transfer.link': 'Stuur als link', 'transfer.linkCopied': 'Link gekopieerd',
      'transfer.linkText': 'Mijn Goishi Hiroi-voortgang: open dit op het andere apparaat',
      'transfer.enter': 'Je code',
      'transfer.load': 'Laden',
      'transfer.loading': 'Bezig…',
      'transfer.done': ({ levels, daily }) => `Klaar. Dit apparaat heeft nu ${levels} ${levels === 1 ? 'level' : 'levels'} en ${daily} ${daily === 1 ? 'dagpuzzel' : 'dagpuzzels'}.`,
      'transfer.bad': 'Die code werkt niet. Misschien is hij verlopen of al gebruikt.',
      'transfer.tooMany': 'Te veel pogingen. Wacht een minuut en probeer het opnieuw.',

      'hint.begin': 'Tik op een steen om te beginnen.',
      'hint.offer': 'Vast? Een hint laat een goede eerste steen zien.',
      'hint.startHere': 'Begin op de gemarkeerde steen.',
      'hint.noTurnBack': 'Je kunt niet terug.',
      'hint.noStone': 'Geen steen in die richting.',
      'hint.diagonal': 'Alleen rechte lijnen, niet schuin.',
      'hint.turnBack': 'Je kunt niet terug zoals je kwam.',
      'hint.jump': 'Je kunt niet over een steen springen.',
      'stones.left': ({ n }) => `<b>${n}</b> ${n === 1 ? 'steen' : 'stenen'} over`,
      'stones.done': 'Alle stenen opgepakt',

      'level': 'Level', 'tutorial': 'Uitleg', 'today': 'Vandaag', 'daily': 'Dagpuzzel',
      'calendar': 'Kalender', 'allLevels': 'Alle levels',
      'title.level': 'Level {n} · Goishi Hiroi', 'title.tutorial': 'Uitleg {n} · Goishi Hiroi',
      'title.daily': 'Dagpuzzel, {date} · Goishi Hiroi',
      'loadFailed': 'Dat level kon niet worden geladen.',
      'offline': 'Kan de server niet bereiken. Ververs de pagina om het opnieuw te proberen.',

      'stuck.title': 'Geen weg meer',
      'stuck.text': ({ n }) => `${n} ${n === 1 ? 'steen' : 'stenen'} over. Probeer het level opnieuw.`,
      'verdict.ofTutorial': 'Uitleg {n} van {total}.',
      'verdict.ofLevel': 'Level {n} van {total}.',
      'verdict.tutorialDone': 'Je kent de regels. Vanaf nu worden de levels langzaam moeilijker.',
      'verdict.boardGrows': 'Hierna wordt het bord {n} × {n}.',
      'verdict.last': 'Je hebt alle {n} levels gehaald. Er komen er meer aan.',
      'v.last': 'Elke steen opgepakt', 'v.tutorialDone': 'Uitleg klaar', 'v.gotIt': 'Begrepen', 'v.cleared': 'Gehaald',
      'unsaved.title': 'Nog niet opgeslagen',
      'unsaved.text': 'Je oplossing kon de server niet bereiken. Controleer je verbinding.',
      'action.next': 'Volgend level', 'action.restart': 'Level opnieuw', 'action.retry': 'Probeer opnieuw',
      'action.today': 'Puzzel van vandaag',
      'action.backTutorial': 'Terug naar uitleg {n}', 'action.backLevel': 'Terug naar level {n}',

      'daily.notYet': 'Die dagpuzzel is er nog niet.', 'daily.unknown': 'Voor die dag is er geen dagpuzzel.',
      'daily.title': 'Dagpuzzel',
      'cal.prev': 'Vorige maand', 'cal.next': 'Volgende maand',
      'cal.play': 'Spelen', 'cal.again': 'Nog een keer', 'cal.today': 'Speel de puzzel van vandaag',
      'cal.solved': 'opgelost', 'cal.none': 'Voor deze dag is er nog geen puzzel.',
      'cal.count': ({ solved, total }) => `${solved} van ${total} opgelost`,
      'daily.doneToday': 'De puzzel van vandaag is klaar. De volgende komt {when}.',
      'daily.doneDay': 'De puzzel van {date}.',
      'daily.streak': ({ n }) => `${n} dagen op rij.`,
      'daily.streakShort': ({ n }) => `${n} dagen op rij`,
      'daily.making': 'De puzzel van vandaag wordt gemaakt. Probeer het over een minuut opnieuw.',
      'standing.faster': 'Sneller dan {p}% van de spelers die hem oplosten.',
      'standing.hinted': 'Opgelost met een hint, dus deze tijd wordt niet vergeleken.',
      'standing.first': 'Jij bent de eerste die hem oplost.',
      'standing.early': 'Je bent een van de eerste {n} die hem oplossen.',
      'share': 'Deel je resultaat', 'shared': 'Gekopieerd. Plak het waar je wilt.',
      'share.head': 'Goishi Hiroi · {date}',
      'share.faster': 'sneller dan {p}%', 'share.hinted': 'met een hint',
      'share.streak': ({ n }) => `🔥 ${n} dagen`,

      'aria.level': ({ tutorial, n }) => `${tutorial ? 'Uitleg' : 'Level'} ${n}`,
      'aria.cleared': ', gehaald', 'aria.locked': ', op slot', 'aria.solved': ', opgelost',
      'aria.today': 'Vandaag, ', 'aria.size': '{n} bij {n}',
      'aria.stone': 'Steen in kolom {x}, rij {y}',
      'mail.playing': 'Bezig met',

      'diff.Easy': 'Makkelijk', 'diff.Medium': 'Gemiddeld', 'diff.Hard': 'Moeilijk', 'diff.Expert': 'Expert', 'diff.Master': 'Meester', 'diff.Tutorial': 'Uitleg',

      'tip.main.1': 'Tik op een steen om te beginnen, dan wordt hij opgepakt. Tik daarna op de andere steen. Je gaat altijd in een rechte lijn.',
      'tip.main.2': 'Bij een steen mag je linksaf of rechtsaf. Pak ze alle vier op.',
      'tip.main.3': 'Je kunt niet over een steen springen: langs een lijn pak je altijd de eerste steen die je tegenkomt.',
      'tip.main.4': 'Je kunt nooit terug zoals je kwam. Kies je eerste steen goed, want sommige beginpunten lopen dood.',
    },
  };

  // Special days, by their kanji (one per day). English comes from the server.
  const SPECIAL = {
    nl: {
      '福': ['Nieuwjaarsdag', 'Een nieuw jaar, een leeg bord. In Japan brengen de eerste dingen van het jaar geluk.', 'Gelukkig nieuwjaar'],
      '晦': ['Oudejaarsavond', 'De laatste puzzel van het jaar. In Japan heet deze avond Ōmisoka.', 'Tot volgend jaar'],
      '灯': ['Kerstavond', 'Kerstavond. Steek de kaarsjes aan en maak het bord leeg.', 'Fijne kerstavond'],
      '聖': ['Kerstmis', 'Eerste kerstdag. Alle stenen al ingepakt?', 'Vrolijk kerstfeest'],
      '愛': ['Valentijnsdag', 'Valentijnsdag. Sommige paden gaan, net als sommige harten, maar één kant op.', 'Fijne Valentijnsdag'],
      '閏': ['Schrikkeldag', '29 februari: een dag die maar eens in de vier jaar bestaat.', 'Een zeldzame overwinning'],
      '花': ['Internationale Vrouwendag', 'Internationale Vrouwendag.', 'Fijne Vrouwendag'],
      '円': ['Pi-dag', 'Pi-dag: 3/14, en π ≈ 3,14159… Go-stenen zijn ook rond.', 'Fijne Pi-dag'],
      '笑': ['1 april', '1 april. Deze puzzel is echt, beloofd.', 'Geen grap: gehaald'],
      '地': ['Dag van de Aarde', 'Dag van de Aarde. Laat het bord schoner achter dan je het aantrof.', 'Fijne Dag van de Aarde'],
      '星': ['Tanabata', 'Tanabata, het Japanse sterrenfeest: schrijf een wens op een strookje papier.', 'Moge je wens uitkomen'],
      '和': ['Internationale Dag van de Vrede', 'De Internationale Dag van de Vrede.', 'Vrede zij met je'],
      '鬼': ['Halloween', 'Halloween. Laat je niet bang maken door de stenen.', 'Fijne Halloween'],
      '春': ['Chinees Nieuwjaar', 'Chinees Nieuwjaar: het begin van de lente in de oude kalender.', 'Gelukkig Chinees Nieuwjaar'],
      '卵': ['Pasen', 'Eerste paasdag. Ergens op dit bord ligt een ei verstopt. (Niet echt.)', 'Vrolijk Pasen'],
      '謎': ['Vrijdag de 13e', 'Vrijdag de 13e. Pech? Niet voor jou.', 'Geluk had er niets mee te maken'],
    },
  };

  const LANGS = ['en', 'nl'];
  const LOCALES = { en: 'en-GB', nl: 'nl-NL' };

  function fromBrowser() {
    for (const tag of navigator.languages || [navigator.language || 'en']) {
      const code = String(tag).slice(0, 2).toLowerCase();
      if (LANGS.includes(code)) return code;
    }
    return 'en';
  }

  /** "auto", "en" or "nl": what the player picked. */
  let choice = 'auto';
  try { choice = localStorage.getItem('gh.lang') || 'auto'; } catch { /* storage blocked */ }
  if (!LANGS.includes(choice)) choice = 'auto'; // also a language that was removed
  let lang = LANGS.includes(choice) ? choice : fromBrowser();

  function t(key, vars = {}) {
    const text = STRINGS[lang][key] ?? STRINGS.en[key] ?? key;
    if (typeof text === 'function') return text(vars);
    return text.replace(/\{(\w+)\}/g, (m, name) => (name in vars ? vars[name] : m));
  }

  /** A text that may not exist (tutorial tips): null when this language doesn't have it. */
  const maybe = (key) => STRINGS[lang][key] ?? null;

  /** A special day in the player's language: { name, kanji, note, greeting }. */
  function special(day) {
    if (!day) return null;
    const own = SPECIAL[lang]?.[day.kanji];
    return own ? { ...day, name: own[0], note: own[1], greeting: own[2] } : day;
  }

  /** Puts the texts into the page: everything with a data-i18n… attribute. */
  function apply(root = document) {
    document.documentElement.lang = lang;
    for (const node of root.querySelectorAll('[data-i18n]')) node.textContent = t(node.dataset.i18n);
    for (const node of root.querySelectorAll('[data-i18n-html]')) node.innerHTML = t(node.dataset.i18nHtml);
    for (const node of root.querySelectorAll('[data-i18n-aria]')) node.setAttribute('aria-label', t(node.dataset.i18nAria));
    for (const node of root.querySelectorAll('[data-i18n-title]')) node.title = t(node.dataset.i18nTitle);
    for (const node of root.querySelectorAll('[data-i18n-href]')) node.setAttribute('href', t(node.dataset.i18nHref));
  }

  window.i18n = {
    t,
    maybe,
    special,
    apply,
    get lang() { return lang; },
    get locale() { return LOCALES[lang]; },
    get choice() { return choice; },
    /** "auto" or a language code; saved for next time. */
    setChoice(value) {
      choice = LANGS.includes(value) ? value : 'auto';
      try {
        if (choice === 'auto') localStorage.removeItem('gh.lang');
        else localStorage.setItem('gh.lang', choice);
      } catch { /* storage blocked: only for this visit */ }
      lang = LANGS.includes(choice) ? choice : fromBrowser();
      apply();
    },
  };
})();
