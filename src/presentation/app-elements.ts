function element<T extends HTMLElement>(selector: string): T {
  const el = document.querySelector<T>(selector);
  if (!el) throw new Error(`Missing ${selector}`);
  return el;
}

/** Centralized, typed DOM contract for the main game screen. */
export function getAppElements() {
  return {
    vsAvatar: element('#vs-avatar'),
    vsAvatarImage: element<HTMLImageElement>('#vs-avatar-image'),
    vsAvatarInitial: element<HTMLElement>('#vs-avatar-initial'),
    vsYouScore: element('#vs-you-score'),
    vsBotScore: element('#vs-bot-score'),
    vsBotLabel: element('#vs-bot-label'),
    vsRivalInitial: element('#vs-rival-initial'),
    jokerButton: element<HTMLButtonElement>('#joker-button'),
    jokerCount: element('#joker-count'),
    shieldCount: element('#shield-count'),
    shieldCounter: element('#shield-counter'),
    scannerButton: element<HTMLButtonElement>('#scanner-button'),
    badDefuserCount: element('#bad-defuser-count'),
    badDefuserIcon: element<HTMLImageElement>('#bad-defuser-icon'),
    vsRing: element('#vs-ring'),
    vsRingFill: element('#vs-ring-fill'),
    vsSeconds: element('#vs-seconds'),
    playOnline: element<HTMLButtonElement>('#play-online'),
    online: element<HTMLDialogElement>('#online'),
    onlineChoose: element('#online-choose'),
    onlineQuick: element<HTMLButtonElement>('#online-quick'),
    onlineCreate: element<HTMLButtonElement>('#online-create'),
    onlineJoin: element<HTMLButtonElement>('#online-join'),
    onlineCode: element<HTMLInputElement>('#online-code'),
    onlineLanguage: element<HTMLSelectElement>('#online-language'),
    onlineStatus: element('#online-status'),
    onlineRoom: element('#online-room'),
    fieldWrap: element('.field-wrap'),
    field: element<HTMLCanvasElement>('#field'),
    menu: element('#menu'),
    menuTitle: element('#menu-title'),
    playBot: element<HTMLButtonElement>('#play-bot'),
    playDaily: element<HTMLButtonElement>('#play-daily'),
    menuButton: element<HTMLButtonElement>('#menu-button'),
    soundButton: element<HTMLButtonElement>('#sound-button'),
    menuSettings: element<HTMLButtonElement>('#menu-settings'),
    menuClose: element<HTMLButtonElement>('#menu-close'),
    word: element('#word'),
    multiplier: element('#multiplier'),
    status: element('#status'),
    toast: element('#toast'),
    dialog: element<HTMLDialogElement>('#settings'),
    settingsClose: element<HTMLButtonElement>('#settings-close'),
    langRu: element<HTMLOptionElement>('#lang-ru'),
    resultDialog: {
      dialog: element<HTMLDialogElement>('#result'),
      title: element('#result-title'),
      playerScore: element('#result-score'),
      rivalScore: element('#result-bot'),
      rivalLabel: element('#result-bot-label'),
      rivalBox: element('#result-bot-box'),
      againButton: element<HTMLButtonElement>('#result-again'),
    },
  };
}
