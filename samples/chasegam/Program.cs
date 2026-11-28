// Chase by Shiru (2012), public-domain source; SMS adaptation by sehugg (2019).
// NES C# port of https://github.com/8bitworkshop/cc65-sms-chase.
// D-pad: move. Start: begin, pause/resume, or return from the result screen.

using static ChaseState;

// Link FamiTone2 functions (from famitone2.s / sounds.s)
static extern void music_play(byte song);
static extern void music_stop();
static extern void music_pause(bool paused);
static extern void sfx_play(byte sound, byte channel);
static extern void famitone_update();

const byte TILE_WALL = 0x40;
const byte TILE_EMPTY = 0x44;
const byte TILE_ITEM = 0x45;
const byte LEVEL_COUNT = 5;

// The level is a 16-by-13 tile grid. row is scratch space for reading one
// nametable row, updates is consumed by the NMI VRAM updater, and choices
// holds the enemy's possible directions.
map = new byte[208];
row = new byte[32];
updates = new byte[22];
choices = new byte[4];

// Actor data uses parallel arrays. Coordinate and remaining-move byte pairs
// retain the original 12:4 fixed-point values without signed arrays.
xLo = new byte[4];
xHi = new byte[4];
yLo = new byte[4];
yHi = new byte[4];
remainingLo = new byte[4];
remainingHi = new byte[4];
speed = new byte[4];
direction = new byte[4];
spawn = new byte[4];

gameState = 0;
level = 0;
lives = 4;
actors = 0;
itemCount = 0;
collected = 0;
spawnWait = 0;
frame = 0;
brightness = 0;
paused = false;
done = false;
cleared = false;

ppu_off();
bank_bg(0);
bank_spr(0);
famitone_init("music_data");
sfx_init("sound_data");
// Keep music playback synchronized with the frame NMI.
unsafe { nmi_set_callback(&famitone_update); }

// Start a new game after each result screen.
while (true)
{
    Title();
    level = 0;
    lives = 4;
    while (lives != 0 && level < LEVEL_COUNT)
    {
        Screen(level);
        Play();
        if (cleared)
            level++;
        else
            lives--;
    }
    Screen(lives == 0 ? LEVEL_COUNT : (byte)(LEVEL_COUNT + 1));
}

ushort X(byte id)
{
    // Reassemble the actor's 12:4 fixed-point horizontal position.
    return (ushort)(xLo[id] | (xHi[id] << 8));
}

ushort Y(byte id)
{
    // Reassemble the actor's 12:4 fixed-point vertical position.
    return (ushort)(yLo[id] | (yHi[id] << 8));
}

// Fade palette brightness; at black, stop rendering and reset screen state.
void Fade(byte target)
{
    if (target == 0)
        music_stop();
    while (brightness != target)
    {
        delay(4);
        if (brightness < target)
            brightness++;
        else
            brightness--;
        pal_bright(brightness);
    }

    if (target == 0)
    {
        ppu_off();
        set_vram_update(0);
        scroll(0, 0);
        bank_bg(0);
        bank_spr(0);
    }
}

void Title()
{
    // Scroll the title into view, then wait for Start while animating its prompt.
    gameState = 0;
    oam_clear();
    vram_adr(NAMETABLE_C);
    vram_fill(0, 1024);
    vram_adr(NAMETABLE_A);

    TitleScreen();
    TitlePalette();
    brightness = 4;
    pal_bright(brightness);
    scroll(0, 240);
    ppu_on_bg();
    delay(20);
    ushort position = 3840;
    sbyte velocity = -128;
    byte blinkWait = 160;
    frame = 0;
    while (true)
    {
        ppu_wait_nmi();
        ushort screenY = (ushort)(position >> 4);
        scroll(0, screenY);
        PAD trigger = pad_trigger(0);
        if (pad_pressed(trigger, PAD.START))
            break;
        if (velocity < 0)
        {
            byte step = (byte)-velocity;
            if (position < step)
            {
                position = 0;
                velocity = (sbyte)(step >> 1);
            }
            else
                position = (ushort)(position - step);
        }
        else
            position = (ushort)(position + (byte)velocity);

        if (velocity > -128)
            velocity = (sbyte)(velocity - 2);
        if (blinkWait != 0)
            blinkWait--;
        else
        {
            pal_col(2, (frame & 32) != 0 ? Black : (byte)0x20);
            frame++;
        }
    }
    scroll(0, 0);
    sfx_play(0, 0);
    for (byte i = 0; i < 16; i++)
    {
        pal_col(2, (i & 1) != 0 ? Black : (byte)0x20);
        delay(4);
    }
    Fade(0);
}

void Screen(byte number)
{
    // Show a level card or an end screen; result screens wait for Start.
    gameState = number < LEVEL_COUNT ? (byte)1 : (byte)3;
    oam_clear();
    vram_adr(NAMETABLE_A);
    if (number < LEVEL_COUNT)
    {
        LevelScreen();
    }
    else if (number == LEVEL_COUNT)
    {
        GameOverScreen();
    }
    else
    {
        WellDoneScreen();
    }

    if (number < LEVEL_COUNT)
    {
        byte[] largeNumbers = [
            0x7a, 0x7b, 0x7c, 0x7d, 0x7c, 0x7d, 0x7e, 0x7f, 0x80, 0x81,
            0x86, 0x7b, 0x87, 0x88, 0x89, 0x8a, 0x8b, 0x8c, 0x8d, 0x7d,
            0x90, 0x91, 0x92, 0x93, 0x94, 0x95, 0x96, 0x7f, 0x94, 0x95
        ];
        byte digit = (byte)(number << 1);
        ushort address = NTADR_A(20, 12);
        for (byte i = 0; i < 3; i++)
        {
            vram_adr(address);
            vram_put(largeNumbers[digit]);
            vram_put(largeNumbers[(byte)(digit + 1)]);
            digit += 10;
            address += 32;
        }
    }

    TitlePalette();
    pal_col(3, White);
    pal_col(6, White);
    ppu_on_bg();
    Fade(4);
    if (number < LEVEL_COUNT)
    {
        music_play(0);
        delay(100);
    }
    else
    {
        music_play(number == LEVEL_COUNT ? (byte)3 : (byte)4);
        frame = 0;
        while (true)
        {
            ppu_wait_nmi();
            byte color = number == LEVEL_COUNT ? (byte)0x25 : (byte)0x21;
            if ((frame & 2) != 0)
                color = number == LEVEL_COUNT ? (byte)0x15 : (byte)0x11;
            pal_col(2, color);
            PAD trigger = pad_trigger(0);
            if (pad_pressed(trigger, PAD.START))
                break;
            frame++;
        }
    }
    Fade(0);
}

void LoadLevel()
{
    // Load the level graphics, extract actor spawn markers, and prepare the
    // collision map and NMI-safe item/HUD update buffer.
    gameState = 2;
    oam_clear();
    vram_adr(NAMETABLE_A);
    switch (level)
    {
        case 0: Level1(); Level1Palette(); break;
        case 1: Level2(); Level2Palette(); break;
        case 2: Level3(); Level3Palette(); break;
        case 3: Level4(); Level4Palette(); break;
        default: Level5(); Level5Palette(); break;
    }

    SpritesPalette();
    vram_adr(NTADR_A(2, 2));
    byte[] stats = [
        0x2c, 0x25, 0x36, 0x25, 0x2c, 0x1a, 0x00, 0x00, 0x27,
        0x25, 0x2d, 0x33, 0x1a, 0x00, 0x00, 0x00, 0x0f, 0x00, 0x00, 0x00, 0x00,
        0x2c, 0x29, 0x36, 0x25, 0x33, 0x1a
    ];

    for (byte i = 0; i < 27; i++)
        vram_put(stats[i]);

    actors = 0;
    itemCount = 0;
    collected = 0;
    spawnWait = 0;
    byte offset = 0;
    ushort address = NTADR_A(0, 4);

    for (byte tileY = 2; tileY < 15; tileY++)
    {
        vram_adr(address);
        vram_read(row, 32);
        vram_adr(address);
        for (byte tileX = 0; tileX < 16; tileX++)
        {
            byte column = (byte)(tileX << 1);
            byte tile = row[column];
            if (tile >= 0x10 && tile <= 0x13)
            {
                xLo[actors] = 0;
                xHi[actors] = tileX;
                yLo[actors] = 0;
                yHi[actors] = tileY;
                remainingLo[actors] = 0;
                remainingHi[actors] = 0;
                direction[actors] = 0;
                spawn[actors] = (byte)(16 + ((tile - 0x10) << 4));
                byte actorSpeed = (byte)(tile - 0x11);
                actorSpeed <<= 1;
                actorSpeed += 10;
                if (tile == 0x10)
                    actorSpeed = 32;
                speed[actors] = actorSpeed;
                actors++;
                byte wait = spawnWait;
                spawnWait = (byte)(wait + 16);
                tile = TILE_EMPTY;
            }
            else if (tile == TILE_ITEM)
                itemCount++;
            map[offset] = tile;
            offset++;
            vram_put(tile);
            vram_put(row[(byte)(column + 1)]);
        }
        address += 64;
    }

    updates[0] = NT_UPD_EOF;
    updates[2] = TILE_EMPTY;
    updates[5] = TILE_EMPTY;
    updates[8] = TILE_EMPTY;
    updates[11] = TILE_EMPTY;
    updates[12] = 0x20;
    updates[13] = 0x4f;
    updates[15] = 0x20;
    updates[16] = 0x50;
    updates[18] = 0x20;
    updates[19] = 0x51;
    updates[21] = NT_UPD_EOF;

    set_vram_update(updates);
    vram_adr(NTADR_A(8, 2));
    Number((byte)(level + 1), 1);
    vram_adr(NTADR_A(19, 2));
    Number(itemCount, 3);
    vram_adr(NTADR_A(29, 2));
    Number((byte)(lives - 1), 1);
    vram_adr(NTADR_A(15, 2));
    Number(0, 3);
    paused = false;
    done = false;
    cleared = false;
    brightness = 0;
    frame = 0;
    scroll(0, 0);
    ppu_on_all();
}

static void Number(byte number, byte digits)
{
    // Write a number as NES tile digits, optionally including leading places.
    byte hundreds = (byte)(number / 100);
    byte tens = (byte)(number / 10);
    tens = (byte)(tens % 10);
    byte ones = (byte)(number % 10);

    if (digits > 2)
        vram_put((byte)(0x10 + hundreds));

    if (digits > 1)
        vram_put((byte)(0x10 + tens));

    vram_put((byte)(0x10 + ones));
}

void DrawActors()
{
    // Emit actors in reverse ID order into OAM.
    byte[] playerSprite = [0, 255, 0x49, 0, 8, 255, 0x4a, 0, 0, 7, 0x4b, 0, 8, 7, 0x4c, 0, 128];
    byte[] enemySprite1 = [0, 255, 0x4d, 1, 8, 255, 0x4e, 1, 0, 7, 0x4f, 1, 8, 7, 0x50, 1, 128];
    byte[] enemySprite2 = [0, 255, 0x4d, 2, 8, 255, 0x4e, 2, 0, 7, 0x4f, 2, 8, 7, 0x50, 2, 128];
    byte[] enemySprite3 = [0, 255, 0x4d, 3, 8, 255, 0x4e, 3, 0, 7, 0x4f, 3, 8, 7, 0x50, 3, 128];

    using var oam = new OamScope();
    for (byte remaining = actors; remaining != 0; remaining--)
    {
        byte id = (byte)(remaining - 1);
        byte x = (byte)(X(id) >> 4);
        byte y = (byte)(Y(id) >> 4);
        byte countdown = spawn[id];

        if (countdown >= 16 || (countdown & 2) != 0)
            y = 240;
        switch (id)
        {
            case 0: oam.meta_spr(x, y, playerSprite); break;
            case 1: oam.meta_spr(x, y, enemySprite1); break;
            case 2: oam.meta_spr(x, y, enemySprite2); break;
            default: oam.meta_spr(x, y, enemySprite3); break;
        }
    }
}

void TryMove(byte id, byte heading)
{
    // Accept a one-tile move only when its destination is inside the maze
    // and is not a wall.
    byte tileX = xHi[id];
    byte tileY = yHi[id];

    switch ((PAD)heading)
    {
        case PAD.LEFT: tileX--; break;
        case PAD.RIGHT: tileX++; break;
        case PAD.UP: tileY--; break;
        case PAD.DOWN: tileY++; break;
        default: return;
    }

    if (tileX >= 16 || tileY < 2 || tileY >= 15)
        return;

    byte index = (byte)(((tileY - 2) << 4) | tileX);
    if (map[index] == TILE_WALL)
        return;

    remainingLo[id] = 0;
    remainingHi[id] = 1;
    direction[id] = heading;
}

void Controls(byte id)
{
    // Continue in the held direction first, then allow a new direction at
    // intersections.
    PAD buttons = pad_state(0);
    byte previous = direction[0];

    if ((buttons & (PAD)previous) != 0)
    {
        buttons &= ~(PAD)previous;
        TryMove(id, previous);
    }

    if (pad_pressed(buttons, PAD.LEFT)) TryMove(id, (byte)PAD.LEFT);
    if (pad_pressed(buttons, PAD.RIGHT)) TryMove(id, (byte)PAD.RIGHT);
    if (pad_pressed(buttons, PAD.UP)) TryMove(id, (byte)PAD.UP);
    if (pad_pressed(buttons, PAD.DOWN)) TryMove(id, (byte)PAD.DOWN);
}

void Enemy(byte id)
{
    // Avoid reversing where possible, choose a legal turn, then bias toward
    // the player when the maze offers a choice.
    byte tileX = xHi[id];
    byte tileY = yHi[id];
    byte index = (byte)(((tileY - 2) << 4) | tileX);
    byte previous = direction[id];
    byte count = 0;
    if (previous != (byte)PAD.RIGHT && tileX > 0 && map[(byte)(index - 1)] != TILE_WALL)
        choices[count++] = (byte)PAD.LEFT;
    if (previous != (byte)PAD.LEFT && tileX < 15 && map[(byte)(index + 1)] != TILE_WALL)
        choices[count++] = (byte)PAD.RIGHT;
    if (previous != (byte)PAD.DOWN && tileY > 2 && map[(byte)(index - 16)] != TILE_WALL)
        choices[count++] = (byte)PAD.UP;
    if (previous != (byte)PAD.UP && tileY < 14 && map[(byte)(index + 16)] != TILE_WALL)
        choices[count++] = (byte)PAD.DOWN;
    if (count == 0)
    {
        if (previous == (byte)PAD.LEFT) TryMove(id, (byte)PAD.RIGHT);
        if (previous == (byte)PAD.RIGHT) TryMove(id, (byte)PAD.LEFT);
        if (previous == (byte)PAD.UP) TryMove(id, (byte)PAD.DOWN);
        if (previous == (byte)PAD.DOWN) TryMove(id, (byte)PAD.UP);
        return;
    }
    byte choice = (byte)(rand8() % count);
    byte heading = choices[choice];
    TryMove(id, heading);
    if (count > 1)
    {
        if (previous != (byte)PAD.DOWN && Y(0) < Y(id)) TryMove(id, (byte)PAD.UP);
        if (previous != (byte)PAD.UP && Y(0) > Y(id)) TryMove(id, (byte)PAD.DOWN);
        if (previous != (byte)PAD.RIGHT && X(0) < X(id)) TryMove(id, (byte)PAD.LEFT);
        if (previous != (byte)PAD.LEFT && X(0) > X(id)) TryMove(id, (byte)PAD.RIGHT);
    }
}

void Collect()
{
    // Remove an item from the map and publish its nametable/HUD changes for
    // the next NMI update.
    byte tileX = xHi[0];
    byte tileY = yHi[0];
    byte index = (byte)(((tileY - 2) << 4) | tileX);
    if (map[index] != TILE_ITEM)
        return;
    map[index] = TILE_EMPTY;
    collected++;
    sfx_play(1, 2);
    ushort rowAddress = tileY;
    rowAddress <<= 6;
    byte column = (byte)(tileX << 1);
    ushort address = rowAddress;
    address += 0x2000;
    ushort columnAddress = column;
    address += columnAddress;
    byte high = (byte)(address >> 8);
    byte low = (byte)address;
    updates[1] = low;
    updates[3] = high;
    updates[4] = (byte)(low + 1);
    address += 32;
    updates[6] = (byte)(address >> 8);
    updates[7] = (byte)address;
    updates[9] = (byte)(address >> 8);
    updates[10] = (byte)(address + 1);
    updates[14] = (byte)(0x10 + collected / 100);
    updates[17] = (byte)(0x10 + collected / 10 % 10);
    updates[20] = (byte)(0x10 + collected % 10);
    // Publish the first address only after all data is ready for the NMI reader.
    updates[0] = high;
}

void Move(byte id)
{
    // Advance one actor by its fixed-point speed and collect only when the
    // player's tile movement completes.
    ushort remaining = (ushort)(remainingLo[id] | (remainingHi[id] << 8));
    if (remaining == 0)
        return;
    byte step = speed[id];
    byte heading = direction[id];
    ushort x = X(id);
    ushort y = Y(id);

    if (heading == (byte)PAD.RIGHT) x += step;
    if (heading == (byte)PAD.LEFT) x -= step;
    if (heading == (byte)PAD.DOWN) y += step;
    if (heading == (byte)PAD.UP) y -= step;
    if (remaining <= step)
    {
        if (remaining < step)
        {
            x = (ushort)(x & 0xff00);
            y = (ushort)(y & 0xff00);
            if (heading == (byte)PAD.LEFT) x += 256;
            if (heading == (byte)PAD.UP) y += 256;
        }
        remaining = 0;
    }
    else
        remaining -= step;
    xLo[id] = (byte)x;
    xHi[id] = (byte)(x >> 8);
    yLo[id] = (byte)y;
    yHi[id] = (byte)(y >> 8);
    remainingLo[id] = (byte)remaining;
    remainingHi[id] = (byte)(remaining >> 8);
    if (id == 0 && remaining == 0)
        Collect();
}

bool Collision(byte id)
{
    // Test overlap of inset actor hitboxes in fixed-point screen coordinates.
    ushort ex = X(id);
    ushort ey = Y(id);
    ushort px = X(0);
    ushort py = Y(0);
    ushort enemyLeft = (ushort)(ex + 64);
    ushort enemyRight = (ushort)(ex + 192);
    ushort enemyTop = (ushort)(ey + 64);
    ushort enemyBottom = (ushort)(ey + 192);
    ushort playerLeft = (ushort)(px + 64);
    ushort playerRight = (ushort)(px + 192);
    ushort playerTop = (ushort)(py + 64);
    ushort playerBottom = (ushort)(py + 192);

    if (enemyLeft >= playerRight) return false;
    if (enemyRight < playerLeft) return false;
    if (enemyTop >= playerBottom) return false;
    if (enemyBottom < playerTop) return false;

    return true;
}

void Play()
{
    // Advance one level until all items are collected or the player collides
    // with an enemy.
    LoadLevel();
    while (!done)
    {
        DrawActors();
        ppu_wait_nmi();
        updates[0] = NT_UPD_EOF;
        frame++;
        if ((frame & 3) == 0)
        {
            if (!paused && brightness < 4) brightness++;
            if (paused && brightness > 2) brightness--;
            pal_bright(brightness);
        }
        PAD trigger = pad_trigger(0);
        if (pad_pressed(trigger, PAD.START))
        {
            if (paused)
                paused = false;
            else
                paused = true;
            music_pause(paused);
        }

        if (paused)
            continue;

        bank_bg((byte)((frame >> 4) & 1));
        bank_spr((byte)((frame >> 3) & 1));
        if (spawnWait != 0)
        {
            spawnWait--;
            if (spawnWait == 0)
                music_play(1);
        }
        if (collected == itemCount)
        {
            music_play(2);
            done = true;
            cleared = true;
        }
        for (byte id = 0; id < actors; id++)
        {
            byte countdown = spawn[id];
            if (countdown != 0)
            {
                if (countdown == 16)
                    sfx_play(id == 0 ? (byte)2 : (byte)3, id);
                spawn[id]--;
                continue;
            }
            if (spawnWait != 0)
                continue;
            if (id != 0 && !cleared && Collision(id))
            {
                music_play(5);
                done = true;
                break;
            }
            Move(id);
            if (remainingLo[id] == 0 && remainingHi[id] == 0)
            {
                if (id == 0)
                    Controls(id);
                else
                    Enemy(id);
            }
        }
    }
    delay(100);
    Fade(0);
}

#nullable disable
// Shared RAM-backed state, accessed by the top-level loop and game helpers.
static class ChaseState
{
    // One byte per cell in the 16-by-13 collision/item grid.
    public static byte[] map;
    // Temporary row data, NMI VRAM command buffer, and enemy turn candidates.
    public static byte[] row;
    public static byte[] updates;
    public static byte[] choices;
    // Actor coordinates and remaining tile movement are 12:4 fixed-point pairs.
    public static byte[] xLo;
    public static byte[] xHi;
    public static byte[] yLo;
    public static byte[] yHi;
    public static byte[] remainingLo;
    public static byte[] remainingHi;
    public static byte[] speed;
    public static byte[] direction;
    // Per-actor spawn countdown and movement speed.
    public static byte[] spawn;
    // Screen state: title, level card, gameplay, or result screen.
    public static byte gameState;
    public static byte level;
    public static byte lives;
    public static byte actors;
    public static byte itemCount;
    public static byte collected;
    public static byte spawnWait;
    public static byte frame;
    public static byte brightness;
    public static bool paused;
    public static bool done;
    public static bool cleared;
}
#nullable restore