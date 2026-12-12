import { t, type Language } from '../i18n';
import { MatchConnection, serverUrl } from '../net/match';
import { normalizeCode, ROOM_CODE, type ClientMessage, type ServerMessage } from '../net/protocol';

export interface OnlineLobbyElements {
  dialog: HTMLDialogElement;
  choose: HTMLElement;
  code: HTMLInputElement;
  language: HTMLSelectElement;
  status: HTMLElement;
  room: HTMLElement;
}

export interface OnlineLobbyOptions {
  elements: OnlineLobbyElements;
  uiLanguage: () => Language;
  gameLanguage: () => Language;
  playerName: () => string;
  playerAvatar: () => string | undefined;
  accessToken: () => string | undefined;
  identityReady: () => Promise<void>;
  onMessage: (message: ServerMessage) => void;
  onDisconnected: () => void;
}

/** Owns the WebSocket lobby and its connection lifecycle; game rules stay in the application. */
export class OnlineLobbyController {
  private readonly url = serverUrl();
  private connection: MatchConnection | undefined;

  constructor(private readonly options: OnlineLobbyOptions) {}

  get available(): boolean {
    return Boolean(this.url);
  }

  send(message: ClientMessage): void {
    this.connection?.send(message);
  }

  open(): void {
    if (!this.url) return;
    this.leave();
    this.showLobby('');
    this.options.elements.code.value = '';
    this.options.elements.language.value = this.options.gameLanguage();
    this.options.elements.dialog.showModal();
  }

  connect(): void {
    this.leave();
    if (!this.url) return;
    const accessToken = this.options.accessToken();
    if (!accessToken) {
      this.showLobby(t(this.options.uiLanguage(), 'offline'));
      return;
    }
    this.showLobby(t(this.options.uiLanguage(), 'connecting'), false);

    const connectionRef: { current?: MatchConnection } = {};
    const connection = new MatchConnection(this.url, accessToken, {
      onMessage: (message) => {
        if (this.connection === connectionRef.current) this.options.onMessage(message);
      },
      onClose: () => {
        if (this.connection !== connectionRef.current) return;
        this.connection = undefined;
        this.options.onDisconnected();
      },
    });
    connectionRef.current = connection;
    this.connection = connection;
  }

  async quickMatch(): Promise<void> {
    await this.options.identityReady();
    this.connect();
    this.send({
      type: 'quick',
      lang: this.options.gameLanguage(),
      name: this.options.playerName(),
      avatar: this.options.playerAvatar(),
    });
  }

  async createRoom(): Promise<void> {
    await this.options.identityReady();
    this.connect();
    this.send({
      type: 'create',
      lang: this.options.gameLanguage(),
      name: this.options.playerName(),
      avatar: this.options.playerAvatar(),
    });
  }

  async joinRoom(): Promise<void> {
    const code = normalizeCode(this.options.elements.code.value);
    if (!ROOM_CODE.test(code)) {
      this.showLobby(t(this.options.uiLanguage(), 'noRoom'));
      return;
    }
    await this.options.identityReady();
    this.connect();
    this.send({
      type: 'join',
      code,
      lang: this.options.gameLanguage(),
      name: this.options.playerName(),
      avatar: this.options.playerAvatar(),
    });
  }

  showLobby(status: string, choosing = true, code?: string): void {
    const { choose, status: statusElement, room } = this.options.elements;
    choose.hidden = !choosing;
    statusElement.textContent = status;
    room.textContent = code ?? '';
    room.hidden = !code;
  }

  leave(): void {
    const connection = this.connection;
    this.connection = undefined;
    connection?.close();
  }

  closeDialog(): void {
    if (this.options.elements.dialog.returnValue !== 'started') this.leave();
    this.options.elements.dialog.returnValue = '';
  }
}
