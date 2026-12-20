import { describe, expect, it } from 'vitest';
import { normalizeCode, parseServerMessage, ROOM_CODE } from './protocol';

describe('parseServerMessage', () => {
  it('reads a message with a type', () => {
    expect(parseServerMessage('{"type":"room","code":"ABCD"}')).toEqual({
      type: 'room',
      code: 'ABCD',
    });
  });

  it('validates every supported message shape before trusting it', () => {
    expect(
      parseServerMessage(
        '{"type":"start","seed":42,"lang":"en","durationMs":60000,"opponent":"Alex","stars":5}',
      ),
    ).toMatchObject({ type: 'start' });
    expect(parseServerMessage('{"type":"start","seed":42,"lang":"ru","durationMs":60000,"opponent":"VK Player","opponentAvatar":"https://sun9.userapi.com/avatar.jpg","stars":5}')).toMatchObject({ opponentAvatar: 'https://sun9.userapi.com/avatar.jpg' });
    expect(parseServerMessage('{"type":"start","seed":42,"lang":"ru","durationMs":60000,"opponent":"VK Player","opponentAvatar":"http://evil.example/avatar.jpg","stars":5}')).toBeUndefined();
    expect(
      parseServerMessage(
        '{"type":"start","seed":-1,"lang":"xx","durationMs":0,"opponent":{},"stars":6}',
      ),
    ).toBeUndefined();
    expect(
      parseServerMessage(
        '{"type":"claimed","by":"you","word":"CAT","tiles":[1,2],"points":300,"bonusPoints":0,"you":300,"opponent":0,"stars":1}',
      ),
    ).toMatchObject({ type: 'claimed' });
    expect(
      parseServerMessage(
        '{"type":"claimed","by":"admin","word":"CAT","tiles":[-1],"points":"300","you":300,"opponent":0,"stars":1}',
      ),
    ).toBeUndefined();
    expect(parseServerMessage('{"type":"pick","tiles":[1,"2"]}')).toBeUndefined();
    expect(parseServerMessage('{"type":"error","reason":"unexpected"}')).toBeUndefined();
    expect(parseServerMessage('{"type":"error","reason":"alreadyInMatch"}')).toEqual({
      type: 'error',
      reason: 'alreadyInMatch',
    });
  });

  it('ignores anything else', () => {
    expect(parseServerMessage('not json')).toBeUndefined();
    expect(parseServerMessage('[1,2]')).toBeUndefined();
    expect(parseServerMessage('{"code":"ABCD"}')).toBeUndefined();
    expect(parseServerMessage('null')).toBeUndefined();
  });
});

describe('room codes', () => {
  it('are four letters without look-alikes', () => {
    expect(ROOM_CODE.test(normalizeCode(' abcd '))).toBe(true);
    expect(ROOM_CODE.test('ABC')).toBe(false);
    expect(ROOM_CODE.test('ABIO')).toBe(false);
    expect(ROOM_CODE.test('AB1D')).toBe(false);
  });
});
