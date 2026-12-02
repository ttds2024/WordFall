import type { ServerMessage } from '../net/protocol';

export interface OnlineGameMessageHandlers {
  waiting(): void;
  room(code: string): void;
  error(reason: Extract<ServerMessage, { type: 'error' }>['reason']): void;
  start(message: Extract<ServerMessage, { type: 'start' }>): void;
  pick(tiles: number[]): void;
  star(message: Extract<ServerMessage, { type: 'star' }>): void;
  hat(tiles: number[]): void;
  claimed(message: Extract<ServerMessage, { type: 'claimed' }>): void;
  rejected(message: Extract<ServerMessage, { type: 'rejected' }>): void;
  end(message: Extract<ServerMessage, { type: 'end' }>): void;
}

/** Routes validated server messages to the matching online-game use case. */
export class OnlineGameMessageController {
  constructor(private readonly handlers: OnlineGameMessageHandlers) {}

  handle(message: ServerMessage): void {
    switch (message.type) {
      case 'waiting':
        this.handlers.waiting();
        break;
      case 'room':
        this.handlers.room(message.code);
        break;
      case 'error':
        this.handlers.error(message.reason);
        break;
      case 'start':
        this.handlers.start(message);
        break;
      case 'pick':
        this.handlers.pick(message.tiles);
        break;
      case 'star':
        this.handlers.star(message);
        break;
      case 'hat':
        this.handlers.hat(message.tiles);
        break;
      case 'claimed':
        this.handlers.claimed(message);
        break;
      case 'rejected':
        this.handlers.rejected(message);
        break;
      case 'end':
        this.handlers.end(message);
        break;
    }
  }
}
