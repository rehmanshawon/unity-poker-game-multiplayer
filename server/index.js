const express = require('express');
const http = require('http');
const crypto = require('crypto');
const cors = require('cors');
const nodemailer = require('nodemailer');
const { Server } = require('socket.io');

const PORT = process.env.PORT || 3001;
const SOCKET_PATH = process.env.SOCKET_PATH || '/teen-patti-socket';
const PUBLIC_GAME_URL = process.env.PUBLIC_GAME_URL || 'https://games.industriallogicmagic.com/teen-patti-poker/';
const SESSION_TTL_MS = 8 * 60 * 60 * 1000; // 8 hours
const MAGIC_LINK_TTL_MS = 15 * 60 * 1000; // 15 minutes
const MAX_SEATS = 4;
const BOOT_AMOUNT = 20;
const INITIAL_CHIPS = 2000;
const MATCHMAKING_SECONDS = 8;

const BOT_NAMES = ['Aarav', 'Priya', 'Vikram', 'Meera', 'Kabir', 'Ananya'];

const magicTokens = new Map(); // token -> { email, expiresAt }
const sessions = new Map(); // sessionToken -> { email, playerName, expiresAt }

const mailTransporter =
  process.env.SMTP_HOST && process.env.SMTP_USER && process.env.SMTP_PASS
    ? nodemailer.createTransport({
        host: process.env.SMTP_HOST,
        port: Number(process.env.SMTP_PORT || 587),
        secure: Number(process.env.SMTP_PORT || 587) === 465,
        auth: { user: process.env.SMTP_USER, pass: process.env.SMTP_PASS }
      })
    : null;

const app = express();
app.use(cors());
app.use(express.json());
app.get('/health', (_req, res) => {
  res.json({ ok: true, service: 'teen-patti-poker', rooms: rooms.size, smtpConfigured: Boolean(mailTransporter) });
});

app.post('/api/auth/magic-link', async (req, res) => {
  const email = String((req.body && req.body.email) || '').trim().toLowerCase();
  if (!email || !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email)) {
    return res.status(400).json({ ok: false, error: 'Please enter a valid email address.' });
  }

  const token = crypto.randomBytes(24).toString('hex');
  magicTokens.set(token, { email, expiresAt: Date.now() + MAGIC_LINK_TTL_MS });
  const magicLink = `${PUBLIC_GAME_URL}?token=${token}`;

  if (mailTransporter) {
    try {
      await mailTransporter.sendMail({
        from: process.env.SMTP_FROM || process.env.SMTP_USER,
        to: email,
        subject: 'Your Teen Patti Poker Login Link',
        text: `Click to enter the Teen Patti Poker Lobby (valid for 15 minutes):\n\n${magicLink}\n\nYour session will remain active for 8 hours.`,
        html: `<p>Click below to enter the <strong>Teen Patti Poker</strong> Lobby (valid for 15 minutes):</p><p><a href="${magicLink}">${magicLink}</a></p><p>Once logged in, your session stays active for <strong>8 hours</strong>.</p>`
      });
      return res.json({ ok: true, emailSent: true, message: 'Login link sent to your email.' });
    } catch (err) {
      console.error('[Auth] SMTP send error:', err.message);
      return res.status(500).json({ ok: false, error: 'Failed to send email. Check SMTP settings.' });
    }
  }

  console.log(`[Auth] Magic login link for ${email}: ${magicLink}`);
  return res.json({
    ok: true,
    emailSent: false,
    devMagicLink: magicLink,
    token,
    message: 'SMTP not configured on server yet — use the instant login link below.'
  });
});

app.post('/api/auth/verify', (req, res) => {
  const token = String((req.body && req.body.token) || '').trim();
  const record = magicTokens.get(token);
  if (!record || Date.now() > record.expiresAt) {
    magicTokens.delete(token);
    return res.status(401).json({ ok: false, error: 'Login link is invalid or expired.' });
  }

  magicTokens.delete(token);
  const sessionToken = crypto.randomBytes(32).toString('hex');
  const expiresAt = Date.now() + SESSION_TTL_MS;
  const playerName = record.email.split('@')[0].slice(0, 18) || 'Player';
  sessions.set(sessionToken, { email: record.email, playerName, expiresAt });

  return res.json({ ok: true, sessionToken, email: record.email, playerName, expiresAt });
});

app.get('/api/auth/session', (req, res) => {
  const authHeader = req.headers.authorization || '';
  const token = authHeader.startsWith('Bearer ')
    ? authHeader.slice(7).trim()
    : String(req.query.sessionToken || '').trim();
  const session = sessions.get(token);
  if (!session || Date.now() > session.expiresAt) {
    sessions.delete(token);
    return res.status(401).json({ valid: false });
  }
  return res.json({ valid: true, email: session.email, playerName: session.playerName, expiresAt: session.expiresAt });
});

const server = http.createServer(app);
const io = new Server(server, {
  path: SOCKET_PATH,
  cors: { origin: '*', methods: ['GET', 'POST'] }
});

const rooms = new Map();
let roomCounter = 1;

// ---------------------------------------------------------------------------
// 3-Card Teen Patti Hand Evaluator (Exact Indian Poker Rankings)
// Card codes: suit*100 + rank, suit 1..4, rank 2..14 (14 = Ace)
// Categories: 6=Trail, 5=Pure Sequence, 4=Sequence, 3=Color, 2=Pair, 1=High Card
// ---------------------------------------------------------------------------
function getSuit(card) { return Math.floor(card / 100); }
function getRank(card) { return card % 100; }

function evaluateTeenPattiHand(cards) {
  const ranks = cards.map(getRank).sort((a, b) => b - a); // descending
  const suits = cards.map(getSuit);
  const isFlush = suits[0] === suits[1] && suits[1] === suits[2];

  // Check sequence: A-K-Q (14,13,12) highest, A-2-3 (14,3,2) second-highest, then 13-12-11 down to 4-3-2
  let isSequence = false;
  let seqScore = 0;
  if (ranks[0] === 14 && ranks[1] === 13 && ranks[2] === 12) {
    isSequence = true;
    seqScore = 14;
  } else if (ranks[0] === 14 && ranks[1] === 3 && ranks[2] === 2) {
    isSequence = true;
    seqScore = 13.5; // A-2-3 is 2nd highest straight in Teen Patti
  } else if (ranks[0] - 1 === ranks[1] && ranks[1] - 1 === ranks[2]) {
    isSequence = true;
    seqScore = ranks[0];
  }

  const isTrail = ranks[0] === ranks[1] && ranks[1] === ranks[2];
  const isPair = !isTrail && (ranks[0] === ranks[1] || ranks[1] === ranks[2] || ranks[0] === ranks[2]);

  if (isTrail) {
    return { category: 6, name: 'TRAIL (THREE OF A KIND)', tiebreakers: [ranks[0]] };
  }
  if (isFlush && isSequence) {
    return { category: 5, name: 'PURE SEQUENCE', tiebreakers: [seqScore] };
  }
  if (isSequence) {
    return { category: 4, name: 'SEQUENCE', tiebreakers: [seqScore] };
  }
  if (isFlush) {
    return { category: 3, name: 'COLOR (FLUSH)', tiebreakers: ranks };
  }
  if (isPair) {
    const pairRank = ranks[0] === ranks[1] ? ranks[0] : ranks[1];
    const kicker = ranks[0] === ranks[1] ? ranks[2] : (ranks[1] === ranks[2] ? ranks[0] : ranks[1]);
    return { category: 2, name: 'PAIR', tiebreakers: [pairRank, kicker] };
  }
  return { category: 1, name: 'HIGH CARD', tiebreakers: ranks };
}

function compareHands(evalA, evalB) {
  if (evalA.category !== evalB.category) return evalA.category - evalB.category;
  for (let i = 0; i < Math.max(evalA.tiebreakers.length, evalB.tiebreakers.length); i++) {
    const a = evalA.tiebreakers[i] || 0;
    const b = evalB.tiebreakers[i] || 0;
    if (a !== b) return a - b;
  }
  return 0;
}

function createShuffledDeck() {
  const deck = [];
  for (let suit = 1; suit <= 4; suit++) {
    for (let rank = 2; rank <= 14; rank++) {
      deck.push(suit * 100 + rank);
    }
  }
  for (let i = deck.length - 1; i > 0; i--) {
    const j = Math.floor(Math.random() * (i + 1));
    [deck[i], deck[j]] = [deck[j], deck[i]];
  }
  return deck;
}

// ---------------------------------------------------------------------------
// Room & Match State
// ---------------------------------------------------------------------------
function createRoom() {
  const roomId = `room_${roomCounter++}`;
  const room = {
    id: roomId,
    phase: 'lobby', // lobby | playing | showdown
    countdown: MATCHMAKING_SECONDS,
    countdownTimer: null,
    botTurnTimer: null,
    seats: Array.from({ length: MAX_SEATS }, (_, idx) => ({
      seatIndex: idx,
      id: null,
      name: '',
      isAI: false,
      chips: INITIAL_CHIPS,
      isReady: false,
      isOccupied: false,
      isBlind: true,
      hasPacked: false,
      cards: []
    })),
    pot: 0,
    currentStake: BOOT_AMOUNT,
    activeTurnSeat: -1,
    winnerSeat: -1,
    winReason: '',
    message: 'Waiting for players...'
  };
  rooms.set(roomId, room);
  return room;
}

function findOrCreateOpenRoom() {
  for (const room of rooms.values()) {
    if (room.phase === 'lobby' && room.seats.some((s) => !s.isOccupied)) {
      return room;
    }
  }
  return createRoom();
}

function serializeRoom(room, revealAll = false) {
  return {
    roomId: room.id,
    phase: room.phase,
    countdown: room.countdown,
    pot: room.pot,
    currentStake: room.currentStake,
    activeTurnSeat: room.activeTurnSeat,
    winnerSeat: room.winnerSeat,
    winReason: room.winReason,
    message: room.message,
    seats: room.seats.map((s) => {
      const evalResult = s.cards.length === 3 ? evaluateTeenPattiHand(s.cards) : null;
      return {
        seatIndex: s.seatIndex,
        id: s.id || '',
        name: s.name,
        isAI: s.isAI,
        chips: s.chips,
        isReady: s.isReady,
        isOccupied: s.isOccupied,
        isBlind: s.isBlind,
        hasPacked: s.hasPacked,
        cards: revealAll && s.isOccupied && !s.hasPacked ? s.cards : [],
        handRank: revealAll && evalResult ? evalResult.name : ''
      };
    })
  };
}

function broadcastRoom(room, revealAll = false) {
  io.to(room.id).emit('room_update', serializeRoom(room, revealAll || room.phase === 'showdown'));
}

function startMatchmakingCountdown(room) {
  if (room.countdownTimer || room.phase !== 'lobby') return;
  room.countdown = MATCHMAKING_SECONDS;
  room.message = `Auto-filling empty seats with AI in ${room.countdown}s...`;
  broadcastRoom(room);

  room.countdownTimer = setInterval(() => {
    if (room.phase !== 'lobby') {
      clearInterval(room.countdownTimer);
      room.countdownTimer = null;
      return;
    }
    room.countdown -= 1;
    if (room.countdown <= 0) {
      clearInterval(room.countdownTimer);
      room.countdownTimer = null;
      fillEmptySeatsWithAIAndStart(room);
    } else {
      room.message = `Auto-filling empty seats with AI in ${room.countdown}s...`;
      broadcastRoom(room);
    }
  }, 1000);
}

function fillEmptySeatsWithAIAndStart(room) {
  if (room.countdownTimer) {
    clearInterval(room.countdownTimer);
    room.countdownTimer = null;
  }

  let botIdx = 0;
  for (const seat of room.seats) {
    if (!seat.isOccupied) {
      seat.isOccupied = true;
      seat.isAI = true;
      seat.id = `bot_${room.id}_${seat.seatIndex}`;
      seat.name = `${BOT_NAMES[botIdx % BOT_NAMES.length]} (AI)`;
      seat.chips = INITIAL_CHIPS;
      seat.isReady = true;
      botIdx++;
    }
  }

  startRound(room);
}

function startRound(room) {
  if (room.botTurnTimer) {
    clearTimeout(room.botTurnTimer);
    room.botTurnTimer = null;
  }

  const deck = createShuffledDeck();
  room.phase = 'playing';
  room.pot = 0;
  room.currentStake = BOOT_AMOUNT;
  room.winnerSeat = -1;
  room.winReason = '';

  for (const seat of room.seats) {
    if (!seat.isOccupied) continue;
    if (seat.chips < BOOT_AMOUNT) seat.chips += 1000;
    seat.chips -= BOOT_AMOUNT;
    room.pot += BOOT_AMOUNT;
    seat.isBlind = true;
    seat.hasPacked = false;
    seat.cards = [deck.pop(), deck.pop(), deck.pop()];
  }

  room.activeTurnSeat = 0;
  room.message = 'Cards dealt! Place your Blind or See Cards.';
  broadcastRoom(room);
  scheduleBotTurnIfNeeded(room);
}

function getActiveSeats(room) {
  return room.seats.filter((s) => s.isOccupied && !s.hasPacked);
}

function advanceTurn(room) {
  const active = getActiveSeats(room);
  if (active.length <= 1) {
    const winner = active[0] || room.seats[0];
    finishHand(room, winner.seatIndex, 'Last Player Standing');
    return;
  }

  for (let offset = 1; offset <= MAX_SEATS; offset++) {
    const candidate = room.seats[(room.activeTurnSeat + offset) % MAX_SEATS];
    if (candidate.isOccupied && !candidate.hasPacked) {
      room.activeTurnSeat = candidate.seatIndex;
      break;
    }
  }

  broadcastRoom(room);
  scheduleBotTurnIfNeeded(room);
}

function finishHand(room, winnerSeatIndex, reason) {
  if (room.botTurnTimer) {
    clearTimeout(room.botTurnTimer);
    room.botTurnTimer = null;
  }

  room.phase = 'showdown';
  room.activeTurnSeat = -1;
  room.winnerSeat = winnerSeatIndex;
  room.winReason = reason;

  const winner = room.seats[winnerSeatIndex];
  if (winner) {
    winner.chips += room.pot;
    const evalResult = winner.cards.length === 3 ? evaluateTeenPattiHand(winner.cards) : null;
    room.message = `${winner.name} wins $${room.pot} (${reason}${evalResult ? ' - ' + evalResult.name : ''})!`;
  }

  broadcastRoom(room, true);
}

function resolveShowdown(room, requesterSeatIndex) {
  const active = getActiveSeats(room);
  if (active.length < 2) return;

  let bestSeat = active[0];
  let bestEval = evaluateTeenPattiHand(bestSeat.cards);

  for (let i = 1; i < active.length; i++) {
    const candidate = active[i];
    const candEval = evaluateTeenPattiHand(candidate.cards);
    if (compareHands(candEval, bestEval) > 0) {
      bestSeat = candidate;
      bestEval = candEval;
    }
  }

  finishHand(room, bestSeat.seatIndex, `Show by ${room.seats[requesterSeatIndex].name}`);
}

function scheduleBotTurnIfNeeded(room) {
  if (room.phase !== 'playing') return;
  const seat = room.seats[room.activeTurnSeat];
  if (!seat || !seat.isAI || seat.hasPacked) return;

  room.botTurnTimer = setTimeout(() => {
    if (room.phase !== 'playing' || room.activeTurnSeat !== seat.seatIndex) return;

    const handEval = evaluateTeenPattiHand(seat.cards);
    const active = getActiveSeats(room);

    if (seat.isBlind && Math.random() < 0.45) {
      seat.isBlind = false;
    }

    // Weak High-Card seen hand may pack if stake rises
    if (!seat.isBlind && handEval.category === 1 && handEval.tiebreakers[0] < 10 && room.currentStake >= BOOT_AMOUNT * 2 && Math.random() < 0.55) {
      seat.hasPacked = true;
      room.message = `${seat.name} packed.`;
      advanceTurn(room);
      return;
    }

    // Show if 2 players remain and bot has Pair+ or pot is large
    if (active.length === 2 && (handEval.category >= 2 || room.pot >= BOOT_AMOUNT * 12) && Math.random() < 0.35) {
      const showCost = seat.isBlind ? room.currentStake : room.currentStake * 2;
      const paid = Math.min(seat.chips, showCost);
      seat.chips -= paid;
      room.pot += paid;
      resolveShowdown(room, seat.seatIndex);
      return;
    }

    // Call (Chaal) or Raise
    const shouldRaise = handEval.category >= 3 && room.currentStake < BOOT_AMOUNT * 8 && Math.random() < 0.35;
    if (shouldRaise) {
      room.currentStake = Math.min(BOOT_AMOUNT * 16, room.currentStake * 2);
    }

    const betAmount = seat.isBlind ? room.currentStake : room.currentStake * 2;
    const paid = Math.min(seat.chips, betAmount);
    seat.chips -= paid;
    room.pot += paid;
    room.message = `${seat.name} ${seat.isBlind ? 'bet Blind' : (shouldRaise ? 'Raised' : 'Chaal')} $${paid}.`;
    advanceTurn(room);
  }, 1200);
}

// ---------------------------------------------------------------------------
// Socket.IO Connection Lifecycle
// ---------------------------------------------------------------------------
io.on('connection', (socket) => {
  let currentRoom = null;
  let mySeatIndex = -1;

  socket.on('join_multiplayer', (payload = {}) => {
    const playerName = (payload.playerName || `Player_${Math.floor(1000 + Math.random() * 9000)}`).slice(0, 18);
    const room = findOrCreateOpenRoom();
    const emptySeat = room.seats.find((s) => !s.isOccupied);
    if (!emptySeat) return;

    emptySeat.isOccupied = true;
    emptySeat.isAI = false;
    emptySeat.id = socket.id;
    emptySeat.name = playerName;
    emptySeat.chips = INITIAL_CHIPS;
    emptySeat.isReady = true;

    currentRoom = room;
    mySeatIndex = emptySeat.seatIndex;
    socket.join(room.id);

    const humanCount = room.seats.filter((s) => s.isOccupied && !s.isAI).length;
    if (humanCount >= MAX_SEATS) {
      fillEmptySeatsWithAIAndStart(room);
    } else {
      startMatchmakingCountdown(room);
      broadcastRoom(room);
    }
  });

  socket.on('start_now', () => {
    if (!currentRoom || currentRoom.phase !== 'lobby') return;
    fillEmptySeatsWithAIAndStart(currentRoom);
  });

  socket.on('see_cards', () => {
    if (!currentRoom || currentRoom.phase !== 'playing' || mySeatIndex < 0) return;
    const seat = currentRoom.seats[mySeatIndex];
    if (!seat || seat.hasPacked) return;

    seat.isBlind = false;
    const evalResult = evaluateTeenPattiHand(seat.cards);
    socket.emit('your_cards', { cards: seat.cards, rankName: evalResult.name });
    currentRoom.message = `${seat.name} saw their cards.`;
    broadcastRoom(currentRoom);
  });

  socket.on('place_bet', (payload = {}) => {
    if (!currentRoom || currentRoom.phase !== 'playing' || currentRoom.activeTurnSeat !== mySeatIndex) return;
    const seat = currentRoom.seats[mySeatIndex];
    if (!seat || seat.hasPacked) return;

    const action = payload.action === 'raise' ? 'raise' : 'chaal';
    if (action === 'raise') {
      currentRoom.currentStake = Math.min(BOOT_AMOUNT * 16, currentRoom.currentStake * 2);
    }

    const cost = seat.isBlind ? currentRoom.currentStake : currentRoom.currentStake * 2;
    const paid = Math.min(seat.chips, cost);
    seat.chips -= paid;
    currentRoom.pot += paid;
    currentRoom.message = `${seat.name} ${seat.isBlind ? 'bet Blind' : (action === 'raise' ? 'Raised' : 'Chaal')} $${paid}.`;
    advanceTurn(currentRoom);
  });

  socket.on('pack_fold', () => {
    if (!currentRoom || currentRoom.phase !== 'playing' || currentRoom.activeTurnSeat !== mySeatIndex) return;
    const seat = currentRoom.seats[mySeatIndex];
    if (!seat || seat.hasPacked) return;

    seat.hasPacked = true;
    currentRoom.message = `${seat.name} packed.`;
    advanceTurn(currentRoom);
  });

  socket.on('request_show', () => {
    if (!currentRoom || currentRoom.phase !== 'playing' || currentRoom.activeTurnSeat !== mySeatIndex) return;
    const active = getActiveSeats(currentRoom);
    if (active.length !== 2) return;

    const seat = currentRoom.seats[mySeatIndex];
    const cost = seat.isBlind ? currentRoom.currentStake : currentRoom.currentStake * 2;
    const paid = Math.min(seat.chips, cost);
    seat.chips -= paid;
    currentRoom.pot += paid;
    resolveShowdown(currentRoom, mySeatIndex);
  });

  socket.on('next_round', () => {
    if (!currentRoom || currentRoom.phase !== 'showdown') return;
    startRound(currentRoom);
  });

  socket.on('refill_chips', () => {
    if (!currentRoom || mySeatIndex < 0) return;
    const seat = currentRoom.seats[mySeatIndex];
    if (seat) {
      seat.chips += 1000;
      broadcastRoom(currentRoom);
    }
  });

  socket.on('disconnect', () => {
    if (!currentRoom || mySeatIndex < 0) return;
    const seat = currentRoom.seats[mySeatIndex];
    if (!seat) return;

    const anyHumansLeft = currentRoom.seats.some((s) => s.seatIndex !== mySeatIndex && s.isOccupied && !s.isAI);
    if (!anyHumansLeft) {
      if (currentRoom.countdownTimer) clearInterval(currentRoom.countdownTimer);
      if (currentRoom.botTurnTimer) clearTimeout(currentRoom.botTurnTimer);
      rooms.delete(currentRoom.id);
      return;
    }

    if (currentRoom.phase === 'playing') {
      seat.isAI = true;
      seat.id = `bot_${currentRoom.id}_${seat.seatIndex}`;
      seat.name = `${seat.name} (AI)`;
      currentRoom.message = `${seat.name} took over after disconnect.`;
      broadcastRoom(currentRoom);
      scheduleBotTurnIfNeeded(currentRoom);
    } else {
      seat.isOccupied = false;
      seat.id = null;
      seat.name = '';
      seat.isReady = false;
      broadcastRoom(currentRoom);
    }
  });
});

server.listen(PORT, () => {
  console.log(`Teen Patti Socket.IO v4 server listening on port ${PORT} (path ${SOCKET_PATH})`);
});
