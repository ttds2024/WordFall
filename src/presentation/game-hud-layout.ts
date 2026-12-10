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
  const scannerSlot = document.querySelector<HTMLElement>('#scanner-slot');
  const badDefuserSlot = document.querySelector<HTMLElement>('#bad-defuser-slot');
  const menuButton = document.querySelector<HTMLButtonElement>('#menu-button');
  const menuSlot = document.querySelector<HTMLElement>('#menu-slot');
  const powerupDock = document.querySelector<HTMLElement>('.powerup-dock');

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
    !scannerSlot ||
    !badDefuserSlot ||
    !menuButton ||
    !menuSlot ||
    !powerupDock
  ) {
    throw new Error('Could not initialize the game HUD');
  }

  jokerSlot.append(joker);
  scannerSlot.append(scanner);
  badDefuserSlot.append(badDefuser);
  menuSlot.append(menuButton);
  addMetricLabel(youScore);
  addMetricLabel(botScore);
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
      flex-direction: row;
      align-items: center;
      gap: 8px;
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
    .hud .vs-metric-label {
      color: var(--muted);
      font-size: 10px;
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
      border: 1px solid var(--panel-border);
      border-radius: 14px;
      background: rgba(32, 47, 54, .82);
    }
    .powerup-label {
      color: var(--muted);
      font-size: 9px;
      font-weight: 900;
      letter-spacing: .1em;
      line-height: 1;
    }
    .powerup-slot .icon-button,
    .powerup-slot .joker-button,
    .powerup-slot .scanner-button,
    .powerup-slot .bad-defuser-counter {
      position: relative;
      inset: auto;
      width: 42px;
      min-width: 42px;
      height: 38px;
      padding: 4px;
      border-radius: 11px;
    }
    .powerup-slot .menu-button {
      display: flex;
      align-items: center;
      justify-content: center;
      flex: none;
      border: 1px solid rgba(183, 255, 84, .45);
      border-radius: 11px;
      background: rgba(183, 255, 84, .07);
      color: var(--fg);
      box-shadow: none;
      cursor: pointer;
    }
    .powerup-slot .menu-button svg { width: 23px; height: 23px; }
    .powerup-slot .joker-button {
      display: flex;
      align-items: center;
      justify-content: center;
      padding: 4px 10px 4px 27px;
      border: 1px solid var(--yellow);
      background: rgba(255, 200, 0, .08);
      box-shadow: none;
    }
    .powerup-slot .joker-star { inset: 8px auto 8px 7px; width: 18px; height: 18px; }
    .powerup-slot .joker-count { right: -7px; bottom: -6px; }
    .powerup-slot .scanner-button {
      display: flex;
      align-items: center;
      justify-content: center;
      flex: none;
      border: 1px solid rgba(183, 255, 84, .55);
      background: rgba(183, 255, 84, .08);
      box-shadow: none;
      cursor: pointer;
    }
    .powerup-slot .scanner-button svg { width: 24px; height: 24px; }
    .powerup-slot .bad-defuser-counter {
      display: flex;
      align-items: center;
      justify-content: center;
      flex: none;
      gap: 5px;
      padding: 4px 7px 4px 27px;
      border: 1px solid #e85d5d;
      background: rgba(232, 65, 65, .08);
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
    .powerup-slot .bad-defuser-counter b { font-size: 14px; }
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
      .hud .vs-seconds small {
        font-size: 8px;
      }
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
        font-size: 14px;
        line-height: 1;
      }
      .powerup-slot .icon-button,
      .powerup-slot .joker-button,
      .powerup-slot .scanner-button,
      .powerup-slot .bad-defuser-counter {
        width: 38px;
        min-width: 38px;
        height: 34px;
      }
      .hud .word-box {
        padding-inline: 12px;
      }
    }
  `;
  document.head.append(style);
}

function addMetricLabel(score: HTMLElement): void {
  const metric = document.createElement('span');
  metric.className = 'vs-metric';
  const label = document.createElement('small');
  label.className = 'vs-metric-label';
  label.dataset.i18n = 'score';
  label.textContent = 'Score';
  score.parentElement?.insertBefore(metric, score);
  metric.append(score, label);
}
