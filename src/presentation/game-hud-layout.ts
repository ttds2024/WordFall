/**
 * Reorganizes the existing HUD nodes into player / timer / opponent cards.
 * Keeping the original nodes preserves all game-controller references and event handlers.
 */
export function setupGameHudLayout(): void {
  const hud = document.querySelector<HTMLElement>('.hud');
  const versus = document.querySelector<HTMLElement>('.versus');
  const you = document.querySelector<HTMLElement>('.vs-you');
  const bot = document.querySelector<HTMLElement>('.vs-bot');
  const wordBox = document.querySelector<HTMLElement>('.word-box');
  const joker = document.querySelector<HTMLButtonElement>('#joker-button');
  const scanner = document.querySelector<HTMLButtonElement>('#scanner-button');
  const badDefuser = document.querySelector<HTMLElement>('#bad-defuser-counter');
  const youScore = document.querySelector<HTMLElement>('#vs-you-score');
  const botScore = document.querySelector<HTMLElement>('#vs-bot-score');
  const jokerSlot = document.querySelector<HTMLElement>('#joker-slot');
  const shieldSlot = document.querySelector<HTMLElement>('#shield-slot');
  const menuButton = document.querySelector<HTMLButtonElement>('#menu-button');
  const menuSlot = document.querySelector<HTMLElement>('#menu-slot');
  const powerupDock = document.querySelector<HTMLElement>('.powerup-dock');
  const menuTitle = document.querySelector<HTMLElement>('#menu-title');

  if (
    !hud ||
    !versus ||
    !you ||
    !bot ||
    !wordBox ||
    !joker ||
    !scanner ||
    !badDefuser ||
    !youScore ||
    !botScore ||
    !jokerSlot ||
    !shieldSlot ||
    !menuButton ||
    !menuSlot ||
    !powerupDock ||
    !menuTitle
  ) {
    throw new Error('Could not initialize the game HUD');
  }

  // Keep the title inside the start menu, above the game-mode buttons.
  document.querySelector<HTMLElement>('#menu')?.prepend(menuTitle);
  jokerSlot.append(joker);
  // Keep the features wired internally, but hide their controls until they return to the dock.
  scanner.hidden = true;
  badDefuser.hidden = true;
  menuSlot.append(menuButton);
  // Keep score values without adding visible text captions.
  you.setAttribute('aria-label', 'Your score and joker stock');
  bot.setAttribute('aria-label', 'Opponent score');

  const style = document.createElement('style');
  style.dataset.gameHud = 'redesigned';
  style.textContent = `
    .hud {
      display: grid;
      grid-template-columns: minmax(0, 1fr) auto;
      grid-template-areas: "versus buttons" "word word";
      align-items: center;
      gap: 10px 14px;
      padding: 12px 14px 10px;
      background: rgba(13, 24, 29, .84);
      -webkit-backdrop-filter: blur(12px);
      backdrop-filter: blur(12px);
    }
    .menu #menu-title {
      grid-area: title;
      position: relative;
      z-index: 2;
      justify-self: center;
      margin: 0;
      color: var(--green);
      font-size: clamp(22px, 3vw, 34px);
      font-weight: 900;
      letter-spacing: .02em;
      line-height: 1.1;
      white-space: nowrap;
      text-shadow: 0 2px 0 rgba(0, 0, 0, .28);
      padding: 0 18px 16px;
      margin-bottom: 2px;
      border-bottom: 2px solid rgba(88, 204, 2, .5);
    }
    .menu .menu-title-pumpkin {
      display: inline-block;
      width: .88em;
      height: .88em;
      margin: 0 .015em;
      object-fit: contain;
      vertical-align: -.08em;
      pointer-events: none;
    }
    :root[data-theme='8bit'] .menu #menu-title {
      font-size: clamp(13px, 2vw, 20px);
      text-shadow: 3px 3px 0 var(--green-edge);
    }
    :root[data-theme='christmas'] .menu #menu-title {
      color: var(--yellow);
      font-family: var(--festive-font, 'Mountains of Christmas', Georgia, serif);
      font-size: clamp(25px, 3.5vw, 40px);
    }
    .hud .versus {
      display: grid;
      grid-area: versus;
      grid-template-columns: minmax(0, 1fr) auto minmax(0, 1fr);
      align-items: center;
      gap: clamp(5px, 1vw, 14px);
      min-width: 0;
    }
    .hud .vs-card {
      display: flex;
      align-items: center;
      gap: clamp(5px, 1vw, 12px);
      min-width: 0;
      padding: 8px 12px;
      border: none;
      border-radius: 22px;
      background: rgba(19, 31, 36, .55);
    }
    .hud .vs-bot {
      justify-content: flex-end;
      border-color: rgba(28, 176, 246, .38);
    }
    .hud .vs-who {
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
      gap: 3px;
      min-width: 0;
    }
    .hud .vs-avatar {
      width: clamp(34px, 4vw, 48px);
      height: clamp(34px, 4vw, 48px);
      font-size: 18px;
      border-width: 2px;
    }
    .hud .vs-avatar img {
      display: block;
      width: 100%;
      height: 100%;
      border-radius: 50%;
      object-fit: cover;
    }
    .hud .vs-avatar img[hidden],
    .hud .vs-avatar #vs-avatar-initial[hidden] {
      display: none;
    }
    .hud .vs-avatar svg {
      width: 65%;
      height: 65%;
    }
    .hud .vs-label {
      color: var(--fg);
      font-size: clamp(11px, 1vw, 15px);
      letter-spacing: .04em;
    }
    .hud .vs-metric {
      display: flex;
      flex-direction: column;
      align-items: center;
      justify-content: center;
      gap: 1px;
      min-width: 48px;
      padding-inline: 8px;
      border-left: 1px solid var(--panel-border);
    }
    .hud .vs-score {
      font-size: clamp(21px, 2.2vw, 34px);
      line-height: 1.05;
      color: var(--green);
    }
    .hud .vs-bot .vs-score {
      color: var(--blue);
    }
    .hud .vs-metric-label { display: none; }
    .hud .vs-seconds small { display: none; }
    .hud .scanner-button[hidden],
    .hud .bad-defuser-counter[hidden] {
      display: none !important;
    }
    .hud .scanner-button {
      display: flex;
      align-items: center;
      justify-content: center;
      flex: none;
      width: 42px;
      min-width: 42px;
      height: 42px;
      padding: 7px;
      border: 1px solid rgba(183, 255, 84, .55);
      border-radius: 14px;
      background: rgba(183, 255, 84, .08);
      box-shadow: none;
      cursor: pointer;
    }
    .hud .scanner-button svg {
      display: block;
      width: 100%;
      height: 100%;
      object-fit: contain;
    }
    .hud .scanner-button:disabled {
      opacity: .35;
      cursor: not-allowed;
      filter: grayscale(1);
    }
    .hud .bad-defuser-counter {
      position: relative;
      display: flex;
      align-items: center;
      justify-content: center;
      flex: none;
      width: 54px;
      min-width: 54px;
      height: 42px;
      gap: 5px;
      padding: 4px 10px 4px 30px;
      border: 1px solid #e85d5d;
      border-radius: 14px;
      background: rgba(232, 65, 65, .08);
      color: #ff8585;
      font-size: 18px;
      line-height: 1;
    }
    .hud .bad-defuser-icon {
      position: absolute;
      left: 7px;
      width: 21px;
      height: 21px;
    }
    .hud .bad-defuser-icon::after {
      content: '';
      position: absolute;
      left: -2px;
      top: 9px;
      width: 25px;
      height: 3px;
      border-radius: 2px;
      background: #ff4545;
      transform: rotate(-45deg);
      box-shadow: 0 0 2px #131f24;
    }
    .hud .bad-defuser-icon img {
      display: block;
      width: 100%;
      height: 100%;
      object-fit: contain;
    }
    .hud .bad-defuser-counter.empty {
      border-color: var(--panel-border);
      color: var(--muted);
      opacity: .7;
    }
    .hud .joker-button {
      position: relative;
      inset: auto;
      flex: none;
      display: flex;
      align-items: center;
      justify-content: center;
      width: auto;
      min-width: 54px;
      height: 42px;
      gap: 5px;
      padding: 4px 10px 4px 30px;
      border: 1px solid var(--yellow);
      border-radius: 14px;
      background: rgba(255, 200, 0, .08);
      box-shadow: none;
    }
    .hud .joker-star {
      inset: 9px auto 9px 8px;
      width: 18px;
      height: 18px;
    }
    .hud .joker-count {
      position: static;
      min-width: 0;
      height: auto;
      padding: 0;
      background: transparent;
      color: var(--yellow);
      font-size: 18px;
      line-height: 1;
    }
    .hud .joker-button.empty {
      border-color: var(--panel-border);
    }
    .hud .joker-button.empty .joker-count {
      background: transparent;
      color: var(--muted);
    }
    .hud .vs-ring {
      width: clamp(54px, 5vw, 72px);
      height: clamp(54px, 5vw, 72px);
    }
    .hud .vs-seconds b {
      font-size: clamp(16px, 1.5vw, 22px);
    }
    .hud .word-box {
      grid-area: word;
      width: 100%;
      padding: 2px 12px 0;
    }
    .powerup-dock {
      display: flex;
      flex: none;
      justify-content: center;
      align-items: stretch;
      gap: 10px;
      padding: 9px 12px 11px;
      border-top: 1px solid var(--panel-border);
      background: rgba(13, 24, 29, .94);
      -webkit-backdrop-filter: blur(12px);
      backdrop-filter: blur(12px);
    }
    .powerup-slot {
      display: flex;
      flex: 1 1 0;
      flex-direction: column;
      align-items: center;
      justify-content: center;
      gap: 4px;
      min-width: 0;
      max-width: 150px;
      min-height: 66px;
      border: 0;
      border-radius: 0;
      background: transparent;
    }
    .powerup-label {
      display: none;
      color: var(--muted);
      font-size: 9px;
      font-weight: 900;
      letter-spacing: .1em;
      line-height: 1;
    }
    /* Bottom dock controls share one square hit-area and one visual icon size. */
    .powerup-slot .icon-button,
    .powerup-slot .joker-button,
    .powerup-slot .scanner-button,
    .powerup-slot .bad-defuser-counter,
    .powerup-slot .shield-counter {
      position: relative;
      inset: auto;
      display: flex;
      flex: none;
      align-items: center;
      justify-content: center;
      box-sizing: border-box;
      width: 44px;
      min-width: 44px;
      height: 44px;
      padding: 0;
      border-radius: 11px;
    }
    .powerup-slot .shield-counter {
      border: 0;
      background: transparent;
      color: #7dffbe;
      box-shadow: none;
      font-size: 16px;
      line-height: 1;
    }
    .powerup-slot .shield-icon {
      display: block;
      width: 24px;
      height: 24px;
      object-fit: contain;
    }
    .powerup-slot .shield-counter.empty {
      color: var(--muted);
      opacity: .65;
    }
    .powerup-slot .shield-counter b {
      position: absolute;
      right: -5px;
      bottom: -5px;
      min-width: 17px;
      padding: 2px 4px;
      border-radius: 9px;
      background: var(--green);
      color: #102018;
      font-size: 11px;
      line-height: 1;
      text-align: center;
      white-space: nowrap;
    }
    .powerup-slot .bad-defuser-counter {
      position: relative;
      inset: auto;
      width: 42px;
      min-width: 42px;
      height: 38px;
      padding: 4px;
      border-radius: 11px;
    }
    .powerup-slot.menu-slot .powerup-label { display: block; color: var(--red); }
    .powerup-slot .exit-game-button { color: var(--red); }
    .powerup-slot .exit-game-button:hover { color: #ff7777; }
    .powerup-slot .menu-button {
      display: flex;
      align-items: center;
      justify-content: center;
      flex: none;
      border: 0;
      border-radius: 11px;
      background: transparent;
      color: var(--fg);
      box-shadow: none;
      cursor: pointer;
    }
    .powerup-slot .menu-button svg,
    .powerup-slot .sound-button svg { width: 24px; height: 24px; }
    .powerup-slot .sound-button { color: var(--green); }
    .powerup-slot .sound-button[data-enabled='false'] { color: var(--muted); }
    .powerup-slot .joker-button {
      border: 0;
      background: transparent;
      box-shadow: none;
    }
    .powerup-slot .joker-star { inset: auto; width: 24px; height: 24px; }
    .powerup-slot .joker-count {
      position: absolute;
      right: -5px;
      bottom: -5px;
      min-width: 17px;
      height: auto;
      padding: 2px 4px;
      border-radius: 9px;
      background: var(--yellow);
      color: #241b05;
      font-size: 11px;
      line-height: 1;
      text-align: center;
    }
    .powerup-slot .scanner-button {
      display: flex;
      align-items: center;
      justify-content: center;
      flex: none;
      border: 0;
      background: transparent;
      box-shadow: none;
      cursor: pointer;
    }
    .powerup-slot .scanner-button svg { width: clamp(24px, 2.2vw, 34px); height: clamp(24px, 2.2vw, 34px); }
    .powerup-slot .bad-defuser-counter {
      display: flex;
      align-items: center;
      justify-content: center;
      flex: none;
      gap: 5px;
      padding: 4px 7px 4px 27px;
      border: 0;
      background: transparent;
      color: #ff8585;
      box-shadow: none;
    }
    .powerup-slot .bad-defuser-counter.empty {
      border-color: var(--panel-border);
      color: var(--muted);
      opacity: .7;
    }
    .powerup-slot .bad-defuser-icon {
      position: absolute;
      left: 5px;
      width: 21px;
      height: 21px;
    }
    .powerup-slot .bad-defuser-icon img {
      display: block;
      width: 100%;
      height: 100%;
      object-fit: contain;
    }
    .powerup-slot .bad-defuser-icon::after {
      content: '';
      position: absolute;
      left: -2px;
      top: 9px;
      width: 25px;
      height: 3px;
      border-radius: 2px;
      background: #ff4545;
      transform: rotate(-45deg);
    }
    .powerup-slot .bad-defuser-counter b {
      font-size: clamp(12px, 1.15vw, 16px);
      white-space: nowrap;
    }
    .powerup-slot .bad-defuser-counter b::before { content: 'x'; }
    .hud .hud-buttons {
      grid-area: buttons;
      align-self: start;
    }
    .hud .icon-button {
      width: 44px;
      height: 44px;
      padding: 0;
    }
    @media (max-width: 599px) {
      .hud {
        gap: 7px 5px;
        padding: 8px 7px 7px;
      }
      .menu #menu-title {
        font-size: 22px;
      }
      :root[data-theme='8bit'] .menu #menu-title {
        font-size: 14px;
      }
      :root[data-theme='christmas'] .menu #menu-title {
        font-size: 25px;
      }
      .hud .versus {
        gap: 4px;
      }
      .hud .vs-card {
        gap: 5px;
        padding: 6px 5px;
        border-radius: 14px;
      }
      .hud .vs-who {
        gap: 4px;
      }
      .hud .vs-avatar {
        width: 28px;
        height: 28px;
        font-size: 12px;
      }
      .hud .vs-label {
        font-size: 9px;
      }
      .hud .vs-metric {
        min-width: 34px;
        padding-inline: 4px;
      }
      .hud .vs-score {
        font-size: clamp(16px, 4vw, 22px);
      }
      .hud .vs-metric-label {
        font-size: 8px;
      }
      .hud .vs-ring {
        width: 44px;
        height: 44px;
      }
      .hud .vs-seconds b {
        font-size: 14px;
      }
      .hud .vs-seconds small { display: none; }
      .hud .scanner-button {
        width: 34px;
        min-width: 34px;
        height: 34px;
        padding: 5px;
        border-radius: 11px;
      }
      .hud .bad-defuser-counter {
        width: 34px;
        min-width: 34px;
        height: 34px;
        padding: 0;
        border-radius: 11px;
      }
      .hud .bad-defuser-icon {
        left: 6px;
        width: 20px;
        height: 20px;
      }
      .hud .bad-defuser-counter b {
        position: absolute;
        right: -5px;
        bottom: -5px;
        min-width: 15px;
        height: 15px;
        padding: 0 3px;
        border-radius: 8px;
        background: #e85d5d;
        color: #fff;
        font-size: 10px;
        line-height: 15px;
      }
      .hud .joker-button {
        min-width: 34px;
        width: 34px;
        height: 34px;
        padding: 0;
        border-radius: 11px;
      }
      .hud .joker-star {
        inset: 7px;
        width: 18px;
        height: 18px;
      }
      .hud .joker-count {
        position: absolute;
        right: -5px;
        bottom: -5px;
        min-width: 15px;
        height: 15px;
        padding: 0 3px;
        border-radius: 8px;
        background: var(--yellow);
        color: var(--bg);
        font-size: 10px;
        line-height: 15px;
      }
      .hud .icon-button {
        width: 34px;
        height: 34px;
        border-radius: 11px;
        font-size: 17px;
      }
      .powerup-dock {
        gap: 6px;
        padding: 7px 8px calc(8px + env(safe-area-inset-bottom));
      }
      .powerup-slot {
        min-height: 60px;
        border-radius: 12px;
      }
      .powerup-label { font-size: 8px; }
      .powerup-slot .bad-defuser-counter b {
        position: static;
        min-width: 0;
        height: auto;
        padding: 0;
        border-radius: 0;
        background: transparent;
        color: inherit;
        font-size: 12px;
        line-height: 1;
      }
      .powerup-slot .shield-counter,
      .powerup-slot .icon-button,
      .powerup-slot .joker-button,
      .powerup-slot .scanner-button,
      .powerup-slot .bad-defuser-counter {
        width: clamp(30px, 8vw, 38px);
        min-width: clamp(30px, 8vw, 38px);
        height: clamp(30px, 8vw, 36px);
      }
      .powerup-slot .menu-button svg,
      .powerup-slot .sound-button svg,
      .powerup-slot .scanner-button svg { width: clamp(19px, 5vw, 24px); height: clamp(19px, 5vw, 24px); }
      .powerup-slot .shield-icon { width: clamp(17px, 4.5vw, 21px); height: clamp(17px, 4.5vw, 21px); }
      .powerup-slot .shield-counter { padding: 0; }
      .powerup-slot .shield-counter b {
        position: absolute;
        right: -5px;
        bottom: -5px;
        min-width: 15px;
        height: 15px;
        padding: 0 3px;
        border-radius: 8px;
        background: #39c99b;
        color: #10251f;
        font-size: 10px;
        line-height: 15px;
      }
      .powerup-slot .shield-counter b::before { content: none; }
      .powerup-slot .joker-star { width: clamp(16px, 4.5vw, 19px); height: clamp(16px, 4.5vw, 19px); }
      .powerup-slot .bad-defuser-icon { width: clamp(17px, 4.5vw, 21px); height: clamp(17px, 4.5vw, 21px); }
      .hud .word-box {
        padding-inline: 12px;
      }
    }

    /* Compact bottom dock: keep the bar shallow while making each power-up easier to spot. */
    .powerup-dock { gap: 8px; padding: 4px 10px 5px; }
    .powerup-slot { min-height: 48px; gap: 0; }
    .powerup-slot .shield-counter,
    .powerup-slot .icon-button,
    .powerup-slot .joker-button { width: 48px; min-width: 48px; height: 44px; }
    .powerup-slot .menu-button svg { width: 32px; height: 32px; }
    .powerup-slot .shield-icon { left: 7px; width: 27px; height: 27px; }
    .powerup-slot .joker-star { inset: 9px auto 9px 9px; width: 26px; height: 26px; }

    /* Native mobile apps and mobile browsers use a shorter dock and larger relative glyphs. */
    :root[data-device='mobile'] .powerup-dock { gap: 5px; padding: 3px 8px calc(4px + env(safe-area-inset-bottom)); }
    :root[data-device='mobile'] .powerup-slot { min-height: 42px; }
    :root[data-device='mobile'] .powerup-slot .shield-counter,
    :root[data-device='mobile'] .powerup-slot .icon-button,
    :root[data-device='mobile'] .powerup-slot .joker-button { width: 44px; min-width: 44px; height: 40px; }
    :root[data-device='mobile'] .powerup-slot .menu-button svg { width: 30px; height: 30px; }
    :root[data-device='mobile'] .powerup-slot .shield-icon { left: 8px; width: 25px; height: 25px; }

    :root[data-device='mobile'] .powerup-slot .joker-star { inset: 8px auto 8px 8px; width: 24px; height: 24px; }


    /* Bot matches have unlimited Joker and Shield: hide stock badges and enlarge both icons. */
    #app[data-mode='bot'] .powerup-slot .joker-button,
    #app[data-mode='bot'] .powerup-slot .shield-counter {
      width: 76px;
      min-width: 76px;
      height: 62px;
    }
    #app[data-mode='bot'] .powerup-slot .joker-star,
    #app[data-mode='bot'] .powerup-slot .shield-icon {
      left: 50%;
      width: 42px;
      height: 42px;
      transform: translate(-50%, -50%);
    }
    #app[data-mode='bot'] .powerup-slot .joker-count[hidden],
    #app[data-mode='bot'] .powerup-slot .shield-counter b[hidden] {
      display: none !important;
    }
    @media (max-width: 599px) {
      #app[data-mode='bot'] .powerup-slot .joker-button,
      #app[data-mode='bot'] .powerup-slot .shield-counter {
        width: 64px;
        min-width: 64px;
        height: 54px;
      }
      #app[data-mode='bot'] .powerup-slot .joker-star,
      #app[data-mode='bot'] .powerup-slot .shield-icon {
        width: 36px;
        height: 36px;
      }
    }

    /* Keep each power-up icon and its stock badge in separate visual zones. */
    .powerup-slot .joker-button,
    .powerup-slot .shield-counter {
      width: 64px;
      min-width: 64px;
      padding: 0;
    }
    .powerup-slot .joker-star,
    .powerup-slot .shield-icon {
      left: 7px;
      right: auto;
      top: 50%;
      bottom: auto;
      width: 24px;
      height: 24px;
      transform: translateY(-50%);
    }
    .powerup-slot .joker-count,
    .powerup-slot .shield-counter b {
      position: absolute;
      top: 50%;
      right: 5px;
      bottom: auto;
      left: auto;
      min-width: 19px;
      width: auto;
      height: 19px;
      padding: 0 3px;
      border-radius: 10px;
      background: var(--yellow);
      color: var(--bg);
      font-size: 11px;
      line-height: 19px;
      text-align: center;
      transform: translateY(-50%);
      white-space: nowrap;
    }
    .powerup-slot .shield-counter b {
      background: #39c99b;
      color: #10251f;
    }
    @media (max-width: 599px) {
      .powerup-slot .joker-button,
      .powerup-slot .shield-counter {
        width: 58px;
        min-width: 58px;
      }
      .powerup-slot .joker-star,
      .powerup-slot .shield-icon {
        left: 6px;
        width: 22px;
        height: 22px;
      }
      .powerup-slot .joker-count,
      .powerup-slot .shield-counter b {
        right: 4px;
        min-width: 18px;
        height: 18px;
        font-size: 10px;
        line-height: 18px;
      }
    }
    /* Bot mode: all four bottom actions share one baseline and one square hit area. */
    #app[data-mode='bot'] .powerup-dock {
      align-items: center;
    }
    #app[data-mode='bot'] .powerup-dock .powerup-slot {
      height: 52px;
      min-height: 52px;
      align-items: center;
      justify-content: center;
      padding: 0;
    }
    #app[data-mode='bot'] .powerup-dock .powerup-slot .joker-button,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .shield-counter,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .sound-button,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .menu-button {
      position: relative;
      inset: auto;
      display: flex;
      flex: 0 0 44px;
      box-sizing: border-box;
      width: 44px;
      min-width: 44px;
      height: 44px;
      min-height: 44px;
      align-items: center;
      justify-content: center;
      padding: 0;
      margin: 0;
      transform: none;
    }
    #app[data-mode='bot'] .powerup-dock .powerup-slot .joker-star,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .shield-icon,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .sound-button svg,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .menu-button svg {
      position: static;
      inset: auto;
      display: block;
      width: 26px;
      height: 26px;
      transform: none;
      object-fit: contain;
    }
    #app[data-mode='bot'] .powerup-dock .powerup-slot .joker-count,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .shield-counter b {
      position: absolute;
      top: auto;
      right: -3px;
      bottom: -3px;
      left: auto;
      min-width: 17px;
      width: auto;
      height: 17px;
      padding: 0 3px;
      font-size: 10px;
      line-height: 17px;
      transform: none;
    }
    @media (max-width: 599px) {
      #app[data-mode='bot'] .powerup-dock .powerup-slot {
        height: 48px;
        min-height: 48px;
      }
      #app[data-mode='bot'] .powerup-dock .powerup-slot .joker-button,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .shield-counter,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .sound-button,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .menu-button {
        flex-basis: 40px;
        width: 40px;
        min-width: 40px;
        height: 40px;
        min-height: 40px;
      }
      #app[data-mode='bot'] .powerup-dock .powerup-slot .joker-star,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .shield-icon,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .sound-button svg,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .menu-button svg {
        width: 24px;
        height: 24px;
      }
    }

    /* Reduce the entire bottom dock to roughly half its previous footprint. */
    .powerup-dock {
      gap: 4px;
      padding: 2px 5px 2px;
    }
    .powerup-dock .powerup-slot {
      min-height: 24px;
      height: 24px;
      gap: 0;
    }
    .powerup-dock .powerup-slot .joker-button,
    .powerup-dock .powerup-slot .shield-counter,
    .powerup-dock .powerup-slot .sound-button,
    .powerup-dock .powerup-slot .menu-button,
    .powerup-dock .powerup-slot .icon-button,
    .powerup-dock .powerup-slot .scanner-button,
    .powerup-dock .powerup-slot .bad-defuser-counter {
      flex: 0 0 22px;
      width: 22px;
      min-width: 22px;
      height: 22px;
      min-height: 22px;
      padding: 0;
      border-radius: 6px;
    }
    .powerup-dock .powerup-slot .joker-star,
    .powerup-dock .powerup-slot .shield-icon,
    .powerup-dock .powerup-slot .sound-button svg,
    .powerup-dock .powerup-slot .menu-button svg,
    .powerup-dock .powerup-slot .scanner-button svg {
      width: 13px;
      height: 13px;
      max-width: 13px;
      max-height: 13px;
    }
    .powerup-dock .powerup-slot .joker-star {
      position: static;
      transform: none;
    }
    .powerup-dock .powerup-slot .shield-icon {
      position: static;
      transform: none;
    }
    .powerup-dock .powerup-slot .joker-count,
    .powerup-dock .powerup-slot .shield-counter b {
      top: auto;
      right: -4px;
      bottom: -3px;
      min-width: 9px;
      height: 9px;
      padding: 0 2px;
      border-radius: 5px;
      font-size: 7px;
      line-height: 9px;
      transform: none;
    }
    #app[data-mode='bot'] .powerup-dock .powerup-slot {
      height: 24px;
      min-height: 24px;
    }
    #app[data-mode='bot'] .powerup-dock .powerup-slot .joker-button,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .shield-counter,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .sound-button,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .menu-button {
      flex-basis: 22px;
      width: 22px;
      min-width: 22px;
      height: 22px;
      min-height: 22px;
    }
    #app[data-mode='bot'] .powerup-dock .powerup-slot .joker-star,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .shield-icon,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .sound-button svg,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .menu-button svg {
      width: 13px;
      height: 13px;
    }
    @media (max-width: 599px) {
      .powerup-dock {
        gap: 3px;
        padding: 2px 4px calc(2px + env(safe-area-inset-bottom));
      }
      .powerup-dock .powerup-slot,
      #app[data-mode='bot'] .powerup-dock .powerup-slot {
        height: 22px;
        min-height: 22px;
      }
      .powerup-dock .powerup-slot .joker-button,
      .powerup-dock .powerup-slot .shield-counter,
      .powerup-dock .powerup-slot .sound-button,
      .powerup-dock .powerup-slot .menu-button,
      .powerup-dock .powerup-slot .icon-button,
      .powerup-dock .powerup-slot .scanner-button,
      .powerup-dock .powerup-slot .bad-defuser-counter,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .joker-button,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .shield-counter,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .sound-button,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .menu-button {
        flex-basis: 20px;
        width: 20px;
        min-width: 20px;
        height: 20px;
        min-height: 20px;
      }
      .powerup-dock .powerup-slot .joker-star,
      .powerup-dock .powerup-slot .shield-icon,
      .powerup-dock .powerup-slot .sound-button svg,
      .powerup-dock .powerup-slot .menu-button svg,
      .powerup-dock .powerup-slot .scanner-button svg,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .joker-star,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .shield-icon,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .sound-button svg,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .menu-button svg {
        width: 12px;
        height: 12px;
        max-width: 12px;
        max-height: 12px;
      }
      .powerup-dock .powerup-slot .joker-count,
      .powerup-dock .powerup-slot .shield-counter b {
        right: -3px;
        bottom: -2px;
        min-width: 8px;
        height: 8px;
        padding: 0 1px;
        font-size: 6px;
        line-height: 8px;
      }
    }

    /* Bot mode: double the bottom action hit areas and icon glyphs. */
    #app[data-mode='bot'] .powerup-dock .powerup-slot {
      height: 44px;
      min-height: 44px;
    }
    #app[data-mode='bot'] .powerup-dock .powerup-slot .joker-button,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .shield-counter,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .sound-button,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .menu-button {
      flex-basis: 44px;
      width: 44px;
      min-width: 44px;
      height: 44px;
      min-height: 44px;
    }
    #app[data-mode='bot'] .powerup-dock .powerup-slot .joker-star,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .shield-icon,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .sound-button svg,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .menu-button svg {
      width: 26px;
      height: 26px;
      max-width: 26px;
      max-height: 26px;
    }
    @media (max-width: 599px) {
      #app[data-mode='bot'] .powerup-dock .powerup-slot {
        height: 40px;
        min-height: 40px;
      }
      #app[data-mode='bot'] .powerup-dock .powerup-slot .joker-button,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .shield-counter,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .sound-button,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .menu-button {
        flex-basis: 40px;
        width: 40px;
        min-width: 40px;
        height: 40px;
        min-height: 40px;
      }
      #app[data-mode='bot'] .powerup-dock .powerup-slot .joker-star,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .shield-icon,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .sound-button svg,
      #app[data-mode='bot'] .powerup-dock .powerup-slot .menu-button svg {
        width: 24px;
        height: 24px;
        max-width: 24px;
        max-height: 24px;
      }
    }


    /* Use the same bottom dock geometry in Bot, PvP and Daily Challenge. */
    :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock {
      align-items: center;
      gap: 4px;
      padding: 2px 5px 2px;
    }
    :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot {
      display: flex;
      height: 44px;
      min-height: 44px;
      align-items: center;
      justify-content: center;
      padding: 0;
      gap: 0;
    }
    :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .joker-button,
    :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .shield-counter,
    :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .sound-button,
    :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .menu-button {
      position: relative;
      inset: auto;
      display: flex;
      flex: 0 0 44px;
      box-sizing: border-box;
      width: 44px;
      min-width: 44px;
      height: 44px;
      min-height: 44px;
      align-items: center;
      justify-content: center;
      padding: 0;
      margin: 0;
      transform: none;
    }
    :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .joker-star,
    :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .shield-icon,
    :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .sound-button svg,
    :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .menu-button svg {
      position: static;
      inset: auto;
      display: block;
      width: 26px;
      height: 26px;
      max-width: 26px;
      max-height: 26px;
      transform: none;
      object-fit: contain;
    }
    /* PvP: use the same four evenly spaced bottom actions as Daily Challenge. */
    #app[data-mode='pvp'] .powerup-dock {
      display: grid;
      grid-template-columns: repeat(4, minmax(0, 1fr));
      justify-items: center;
      align-items: center;
      justify-content: stretch;
      gap: 0;
      width: 100%;
      box-sizing: border-box;
    }
    #app[data-mode='pvp'] .powerup-dock .powerup-slot {
      box-sizing: border-box;
      width: 100%;
      min-width: 0;
      max-width: none;
      flex: none;
      justify-content: center;
    }
    #app[data-mode='pvp'] .powerup-dock #joker-slot,
    #app[data-mode='pvp'] .powerup-dock #shield-slot {
      flex: none;
      width: 100%;
      min-width: 0;
      max-width: none;
    }
    #app[data-mode='pvp'] .powerup-dock #joker-button,
    #app[data-mode='pvp'] .powerup-dock #shield-counter {
      margin-inline: auto;
    }
    #app[data-mode='pvp'] .powerup-dock #sound-slot,
    #app[data-mode='pvp'] .powerup-dock #menu-slot {
      justify-content: center;
    }

    /* PvP displays the player's actual Shop stock beside Joker and Shield. */
    #app[data-mode='pvp'] .powerup-dock .powerup-slot .joker-count,
    #app[data-mode='pvp'] .powerup-dock .powerup-slot .shield-counter b {
      position: absolute;
      top: auto;
      right: -3px;
      bottom: -3px;
      left: auto;
      min-width: 17px;
      width: auto;
      height: 17px;
      padding: 0 3px;
      font-size: 10px;
      line-height: 17px;
      transform: none;
    }
    /* Bot inventory is unlimited, so no numeric stock badges are shown. */
    #app[data-mode='bot'] .powerup-dock .powerup-slot .joker-count,
    #app[data-mode='bot'] .powerup-dock .powerup-slot .shield-counter b {
      display: none !important;
    }
    @media (max-width: 599px) {
      :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock {
        gap: 3px;
        padding: 2px 4px calc(2px + env(safe-area-inset-bottom));
      }
      :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot {
        height: 40px;
        min-height: 40px;
      }
      :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .joker-button,
      :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .shield-counter,
      :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .sound-button,
      :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .menu-button {
        flex-basis: 40px;
        width: 40px;
        min-width: 40px;
        height: 40px;
        min-height: 40px;
      }
      :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .joker-star,
      :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .shield-icon,
      :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .sound-button svg,
      :is(#app[data-mode='bot'], #app[data-mode='pvp'], #app[data-mode='daily']) .powerup-dock .powerup-slot .menu-button svg {
        width: 24px;
        height: 24px;
        max-width: 24px;
        max-height: 24px;
      }
    }

    /* Daily Challenge owns finite Joker / Shield stock: keep each count legible beside its icon. */
    #app[data-mode='daily'] .powerup-dock #joker-slot,
    #app[data-mode='daily'] .powerup-dock #shield-slot {
      flex: 0 0 76px;
      min-width: 76px;
      max-width: 76px;
    }
    #app[data-mode='daily'] .powerup-dock #joker-button,
    #app[data-mode='daily'] .powerup-dock #shield-counter {
      position: relative;
      flex: 0 0 72px;
      width: 72px;
      min-width: 72px;
      height: 44px;
      min-height: 44px;
    }
    #app[data-mode='daily'] .powerup-dock #joker-button .joker-star,
    #app[data-mode='daily'] .powerup-dock #shield-counter .shield-icon {
      position: absolute;
      top: 50%;
      right: auto;
      bottom: auto;
      left: 7px;
      width: 27px;
      height: 27px;
      transform: translateY(-50%);
    }
    #app[data-mode='daily'] .powerup-dock #joker-button .joker-count,
    #app[data-mode='daily'] .powerup-dock #shield-counter #shield-count {
      position: absolute;
      top: 50%;
      right: 4px;
      bottom: auto;
      left: auto;
      display: grid;
      place-items: center;
      box-sizing: border-box;
      min-width: 25px;
      width: auto;
      height: 25px;
      padding: 0 4px;
      border-radius: 13px;
      font-size: 12px;
      font-weight: 900;
      line-height: 25px;
      text-align: center;
      white-space: nowrap;
      transform: translateY(-50%);
      z-index: 1;
    }
    /* Daily Challenge: distribute the four bottom actions evenly across the full dock. */
    #app[data-mode='daily'] .powerup-dock {
      display: grid;
      grid-template-columns: repeat(4, minmax(0, 1fr));
      justify-items: center;
      align-items: center;
      justify-content: stretch;
      gap: 0;
      width: 100%;
      box-sizing: border-box;
    }
    #app[data-mode='daily'] .powerup-dock .powerup-slot {
      box-sizing: border-box;
      width: 100%;
      min-width: 0;
      max-width: none;
      flex: none;
      justify-content: center;
    }
    #app[data-mode='daily'] .powerup-dock #joker-slot,
    #app[data-mode='daily'] .powerup-dock #shield-slot {
      flex: none;
      width: 100%;
      min-width: 0;
      max-width: none;
    }
    #app[data-mode='daily'] .powerup-dock #joker-button,
    #app[data-mode='daily'] .powerup-dock #shield-counter {
      margin-inline: auto;
    }
    #app[data-mode='daily'] .powerup-dock #sound-slot,
    #app[data-mode='daily'] .powerup-dock #menu-slot {
      justify-content: center;
    }

    @media (max-width: 599px) {
      #app[data-mode='daily'] .powerup-dock #joker-slot,
      #app[data-mode='daily'] .powerup-dock #shield-slot {
        flex-basis: 70px;
        min-width: 70px;
        max-width: 70px;
      }
      #app[data-mode='daily'] .powerup-dock #joker-button,
      #app[data-mode='daily'] .powerup-dock #shield-counter {
        flex-basis: 66px;
        width: 66px;
        min-width: 66px;
        height: 40px;
        min-height: 40px;
      }
      #app[data-mode='daily'] .powerup-dock #joker-button .joker-star,
      #app[data-mode='daily'] .powerup-dock #shield-counter .shield-icon {
        left: 6px;
        width: 24px;
        height: 24px;
      }
      #app[data-mode='daily'] .powerup-dock #joker-button .joker-count,
      #app[data-mode='daily'] .powerup-dock #shield-counter #shield-count {
        right: 3px;
        min-width: 23px;
        height: 23px;
        padding: 0 3px;
        font-size: 11px;
        line-height: 23px;
      }
    }

  `;
  document.head.append(style);
}

