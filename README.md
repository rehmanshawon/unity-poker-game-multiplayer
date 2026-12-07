# Teen Patti Poker (3-Card Indian Poker)

> **Multiplayer (Socket.IO v4) + Instant AI Table**

A 4-seat 3-Card Indian Poker (Teen Patti) game built with **Unity 6**, **WebGL**, and a **Node.js + Socket.IO v4** authoritative server, featured in the **Industrial Logic Magic** browser arcade.

---

## Play Live

- **Play Teen Patti Poker:** [https://games.industriallogicmagic.com/teen-patti-poker/](https://games.industriallogicmagic.com/teen-patti-poker/)
- **Industrial Logic Magic Games Portal:** [https://games.industriallogicmagic.com/](https://games.industriallogicmagic.com/)

---

## Features & Game Modes

- **Play with AI (Instant Offline Mode):** Seats you at Seat 0 with 3 local AI bots (`Aarav`, `Priya`, `Vikram`) for zero-latency play.
- **Multiplayer (Real Players + AI Seat-Fill):** Connects over Socket.IO v4 (`server/index.js`), runs an `8-second` matchmaking countdown (or **Start Now with AI**), auto-fills empty seats with AI bots, seamlessly converts disconnected humans mid-hand to AI, and falls back gracefully to local AI if offline (`4s` timeout).
- **Authentic 3-Card Teen Patti Rankings:**
  1. **Trail / Three of a Kind** (`A-A-A` down to `2-2-2`)
  2. **Pure Sequence / Straight Flush** (`A-K-Q` > `A-2-3` > `K-Q-J` ... `4-3-2`)
  3. **Sequence / Straight** (`A-K-Q` > `A-2-3` > `K-Q-J` ... `4-3-2`)
  4. **Color / Flush**
  5. **Pair**
  6. **High Card**
- **Blind vs. Seen Betting:** Seen players bet `2x` the Blind stake (`Chaal` / `Raise 2x`); Blind players bet `1x`. Includes **See Cards**, **Pack**, **Show** (when 2 active players remain), and **Refill (`+$1,000`)**.

---

## Running the Node.js Server Locally

```bash
cd server
npm install
npm start
```

---

## Tech Stack & Project Structure

- **Unity Client (`6000.5.1f1` WebGL):**
  - `Assets/Plugins/WebGL/SocketIOBridge.jslib` & `Assets/Scripts/TeenPatti/SocketIOManager.cs` — WebGL `socket.io-client` v4.8.1 bridge
  - `Assets/Scripts/TeenPatti/LocalTeenPattiController.cs` & `MultiplayerTeenPattiController.cs` — Dual-mode `ITeenPattiGameController` implementations
  - `Assets/Scripts/TeenPatti/TeenPattiHandEvaluator.cs` & `TeenPattiModels.cs` — 3-card Teen Patti hand evaluator & DTOs
  - `Assets/Scripts/TeenPatti/TeenPattiUIManager.cs` — `1920×1080` Lobby + 4-Seat Table UI
  - `Assets/Editor/TeenPattiSceneBuilder.cs` — Scene & Build Settings setup (`Assets/Scenes/TeenPatti.unity` at index `0`)
- **Backend (`server/`):**
  - `server/index.js` & `server/package.json` — Express + Socket.IO v4 authoritative 4-seat Teen Patti server
