# VK Games client integration

The web client initializes [VK Bridge](https://dev.vk.ru/ru/bridge/overview)
through `@vkontakte/vk-bridge` when the game starts.

- `VKWebAppInit` initializes communication with the VK host.
- `VKWebAppGetUserInfo` reads the current player's display name. The name is
  used in the multiplayer lobby and match UI.
- If the game is opened outside VK, or the host does not support a Bridge
  method, initialization fails gracefully and the existing profile/guest name
  is used. Game startup and the standalone browser build do not wait for VK.
- The Bridge profile name is display data, not proof of identity. The PvP
  rating identity remains the existing browser-local player UUID. Do not treat
  a client-provided VK user ID or display name as authenticated identity on the
  game server; account linking requires server-side validation.

Install dependencies and build as usual:

```bash
npm ci
npm run build
```

The same Vite build can be hosted by VK Games. Configure the VK game entry to
load the built client and keep the ASP.NET Core multiplayer server URL in the
existing client/server configuration.
