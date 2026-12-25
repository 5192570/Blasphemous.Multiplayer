#!/usr/bin/env bash
# One-command two-player test on one Linux PC: git pull, build, copy the mod into player 1's game,
# then start the server, player 1 and player 2. Steam has to be running, with the game's launch options
# left empty: this script starts both copies itself.
#
# Usage: tools/coop-test/coop-test.sh [--no-pull] [--no-launch]
#   --no-pull    use the code as it is (offline, or with local edits)
#   --no-launch  stop after copying the mod
#
# The server stays in this terminal. It stops by itself once both games are closed and nobody else
# is connected; Esc stops it earlier, and the games keep running.
# Its output is also kept in publish/server.log, until the next run.
# Player 1's window is put top left and player 2's bottom right, once; move them as you like after that.
# --8bitdo shows player 1's game the 8BitDo Pro 2 Wired as an Xbox 360 pad (pad360.py), for button
# prompts in place of numbers. Without it, both games get their real controllers.
# Both copies get AcceptInputInBackground and AutoConnect switched on in their mod config.
# Every path below can be overridden with an environment variable of the same name.
set -euo pipefail

main() {
    local here repo
    here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
    repo="$(cd "$here/../.." && pwd)"

    GAME_DIR="${GAME_DIR:-/mnt/garage/Games/Steam Library Linux/steamapps/common/Blasphemous}"
    PLAYER2_START="${PLAYER2_START:-$HOME/Public/ClaudeHome/blasphemous-coop/start-player2.sh}"
    STEAM_APP_ID="${STEAM_APP_ID:-774361}"
    PORT="${PORT:-27051}"
    PLAYER1_TIMEOUT="${PLAYER1_TIMEOUT:-180}"
    PADS_DIR="${PADS_DIR:-/dev/input/by-id}"

    local pull=1 launch=1 eightbitdo=0 arg
    for arg in "$@"; do
        case "$arg" in
            --no-pull) pull=0 ;;
            --no-launch) launch=0 ;;
            --8bitdo) eightbitdo=1 ;;
            *) die "unknown option: $arg" ;;
        esac
    done

    export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}"
    export PATH="$DOTNET_ROOT:$PATH"
    command -v dotnet >/dev/null || die "the .NET SDK was not found in $DOTNET_ROOT or on PATH"
    [[ -d "$GAME_DIR/Modding" ]] || die "no Modding folder in $GAME_DIR (is the drive mounted?)"
    [[ -x "$PLAYER2_START" ]] || die "player 2's start script was not found: $PLAYER2_START"

    # Replacing the mod under a running game, or keeping an old server, gives a mixed test.
    [[ -x "$GAME_DIR/start_blas1_modded.sh" ]] || die "no start_blas1_modded.sh in $GAME_DIR"
    if game_running; then
        die "Blasphemous is already running. Close it, or end every copy with: pkill -f 'Blasphemous\.x86_64'"
    fi
    if port_open; then die "something already listens on port $PORT. End an old server with: pkill -f blas1mpserver"; fi
    # Player 1 finds its Steam saves only while Steam runs.
    pgrep -x steam >/dev/null || die "Steam is not running: start it first"

    cd "$repo"
    # The build rewrites this tracked file, which would block the next pull.
    local tracked_dll=resources/data/Blasphemous.Multiplayer.Common.dll

    if (( pull )); then
        step "Pulling $(git branch --show-current)"
        git restore -- "$tracked_dll"
        local before
        before="$(git rev-parse HEAD)"
        git pull --ff-only || die "the pull failed; fix it, or run with --no-pull to use the code as it is"
        # Continue with the pulled version of this script.
        if [[ "$(git rev-parse HEAD)" != "$before" ]]; then
            local next=(--no-pull)
            (( launch )) || next+=(--no-launch)
            (( ! eightbitdo )) || next+=(--8bitdo)
            exec "$here/coop-test.sh" "${next[@]}"
        fi
    fi

    step "Building $(git rev-parse --short HEAD)"
    local server_dir="$repo/publish/BlasServer-linux-x64"
    # The game copy is done below, only once everything has built.
    dotnet build Blasphemous.Multiplayer.sln -c Release -p:DevFolder=/nonexistent/ -v quiet -clp:ErrorsOnly
    dotnet publish Blasphemous.Multiplayer.Server/Blasphemous.Multiplayer.Server.csproj \
        -c Release -r linux-x64 -o "$server_dir" -v quiet -clp:ErrorsOnly
    git restore -- "$tracked_dll"

    step "Copying the mod to player 1 (player 2 copies it from there when it starts)"
    cp -r "$repo/publish/BlasClient/." "$GAME_DIR/Modding/"
    # Player 2 has no config before its first start; it then gets a copy of player 1's.
    local copy config
    for copy in "$GAME_DIR" "$(dirname "$PLAYER2_START")/player2/game"; do
        config="$copy/BepInEx/config/Blasphemous.Multiplayer.Client.cfg"
        if [[ -f "$config" ]]; then
            turn_on "$config" AcceptInputInBackground
            turn_on "$config" AutoConnect
        else
            echo "Note: no mod config yet, so controllers in the background and automatic connection stay off: $config"
        fi
    done

    if (( ! launch )); then
        step "Done (--no-launch)"
        return
    fi

    # A copy started without its controller gets every input device (player 1) or none (player 2).
    step "Checking the controllers"
    # Read by pad360.py, which player 1 is started through.
    mkdir -p "$repo/publish"
    rm -f "$repo/publish/pad360-on" "$repo/publish/pad360-p1.log"
    if (( eightbitdo )); then
        : >"$repo/publish/pad360-on"
        echo "Player 1: Xbox 360 stand-in for the 8BitDo is on."
    fi
    local conf n name
    conf="$(dirname "$PLAYER2_START")/pads.conf"
    for n in 1 2; do
        name="$(sed -n "s/^PLAYER${n}_PAD=//p" "$conf")"
        if [[ -n "$name" && -e "$PADS_DIR/usb-$name-event-joystick" ]]; then
            echo "Player $n's controller: $name"
        else
            echo "Player $n's controller ($name, in $conf) is not there. Connected now:"
            ls "$PADS_DIR" 2>/dev/null | grep -- '-event-joystick$' || echo "  none"
            die "games not started: without its controller, player 1 would listen to both and player 2 to none"
        fi
    done

    # The server reads its keys from this terminal, so it runs in front and the games start behind it.
    local terminal
    terminal="$(stty -g 2>/dev/null || true)"
    start_games &
    local helpers=$!
    stop_server_after_games "$server_dir/blas1mpserver -p $PORT" &
    helpers+=" $!"
    # Otherwise a start_games still waiting for player 1 would add a second player 2 to the next run.
    trap "kill $helpers 2>/dev/null || true" EXIT
    step "Starting the server on port $PORT (Esc stops it)"
    "$server_dir/blas1mpserver" -p "$PORT" | tee "$repo/publish/server.log" || true
    # The server changes the terminal's settings to read single keys.
    [[ -z "$terminal" ]] || stty "$terminal" || true
    step "The server has stopped"
}

start_games() {
    local i log="$GAME_DIR/BepInEx/LogOutput.log" started
    for (( i = 0; i < 20; i++ )); do port_open && break; sleep 0.5; done
    port_open || die "the server did not open port $PORT: games not started"

    started="$(mktemp)"
    trap 'rm -f "$started"' EXIT
    # Started here, not through Steam, so nothing has to be set in Steam's launch options.
    step "Starting player 1"
    (cd "$GAME_DIR" && SteamAppId="$STEAM_APP_ID" SteamGameId="$STEAM_APP_ID" \
        exec setsid "$here/pad360.py" 1 ./start_blas1_modded.sh) >"${TMPDIR:-/tmp}/blas-player1.log" 2>&1 </dev/null &

    # BepInEx starts a new log each run and writes this line once the mods are loaded.
    for (( i = 0; i < PLAYER1_TIMEOUT; i++ )); do
        # $$ is the main script: without it this run is over, however it ended.
        kill -0 $$ 2>/dev/null || return 0
        if [[ "$log" -nt "$started" ]] && grep -qs 'Chainloader startup complete' "$log"; then
            local first
            first="$(game_windows | head -n 1)"
            step "Starting player 2"
            : >"$started"
            setsid "$PLAYER2_START" >"${TMPDIR:-/tmp}/blas-player2.log" 2>&1 </dev/null &
            wait_for_player2 "$started"
            report_games
            place_windows "$first" || echo "Note: the windows were not placed."
            return
        fi
        sleep 1
    done
    die "player 1 did not load its mods within $PLAYER1_TIMEOUT s: player 2 not started (see ${TMPDIR:-/tmp}/blas-player1.log)"
}

# Player 2 takes longer to start, and its window settles only once it has loaded.
wait_for_player2() {
    local marker="$1" i log
    log="$(dirname "$PLAYER2_START")/player2/game/BepInEx/LogOutput.log"
    for (( i = 0; i < PLAYER1_TIMEOUT; i++ )); do
        if [[ "$log" -nt "$marker" ]] && grep -qs 'Chainloader startup complete' "$log"; then return; fi
        sleep 1
    done
    echo "Note: player 2 did not report that it loaded."
}

# Process IDs of the running games, found by what they execute (wrappers only name the game).
# A game that crashes while closing can leave a copy of itself behind that has no window, a single
# thread and ignores SIGTERM. That is not a running game: a real one has dozens of threads.
game_pids() {
    local p
    for p in /proc/[0-9]*; do
        if [[ "$(readlink "$p/exe" 2>/dev/null)" == */Blasphemous.x86_64 ]] &&
            ! grep -qs '^Threads:[[:space:]]*1$' "$p/status"; then echo "${p#/proc/}"; fi
    done
}

# There must be exactly two games. What runs is kept in publish/games.log, for when there are not.
report_games() {
    local pids pid
    pids="$(game_pids)"
    for pid in $pids; do
        echo "pid $pid, started by: $(ps -o ppid=,lstart= -p "$pid")"
        echo "  folder: $(readlink "/proc/$pid/cwd" 2>/dev/null)"
        echo "  command: $(tr '\0' ' ' <"/proc/$pid/cmdline" 2>/dev/null)"
    done >"$repo/publish/games.log" || true
    pid="$(grep -c . <<<"$pids" || true)"
    if [[ "$pid" == 2 ]]; then
        echo "Two games are running."
    else
        echo "Warning: $pid games are running instead of 2. Details: $repo/publish/games.log"
    fi
}

# IDs of the game's windows (the server's terminal has a longer title).
game_windows() { wmctrl -l 2>/dev/null | awk '$4 == "Blasphemous" && NF == 4 { print $1 }' || true; }

# Player 1 (the window that was there first) goes top left, player 2 bottom right, inside the main
# monitor's usable area. Repeated for a while, because the game sets its window again as it loads.
place_windows() {
    local first="$1" second="" i
    [[ -n "$first" ]] && command -v xrandr xprop >/dev/null || return 1
    for (( i = 0; i < 60; i++ )); do
        second="$(game_windows | grep -vx "$first" | head -n 1 || true)"
        [[ -n "$second" ]] && break
        sleep 1
    done
    [[ -n "$second" ]] || return 1

    # The work area is one box over all monitors, so cut it to the main one.
    local mw mh mx my wx wy ww wh left top right bottom
    read -r mw mh mx my < <(xrandr --query | sed -nE 's/.* connected primary ([0-9]+)x([0-9]+)\+([0-9]+)\+([0-9]+).*/\1 \2 \3 \4/p') || return 1
    read -r wx wy ww wh < <(xprop -root _NET_WORKAREA | sed -nE 's/.*= ([0-9]+), ([0-9]+), ([0-9]+), ([0-9]+).*/\1 \2 \3 \4/p') || return 1
    left=$(( mx > wx ? mx : wx )); top=$(( my > wy ? my : wy ))
    right=$(( mx + mw < wx + ww ? mx + mw : wx + ww ))
    bottom=$(( my + mh < wy + wh ? my + mh : wy + wh ))

    # Positions are the game area without the frame: a 1 px border, and 35 px with the title bar.
    local border=1 title=35 width height
    # Once, after the game has settled: afterwards the windows are yours to move.
    sleep 5
    second="$(game_windows | grep -vx "$first" | tail -n 1 || true)"
    [[ -n "$second" ]] || return 1
    read -r width height < <(wmctrl -lG | awk -v id="$second" '$1 == id { print $5, $6 }') || return 1
    wmctrl -ir "$first" -e "0,$(( left + border )),$(( top + title )),-1,-1" || return 1
    wmctrl -ir "$second" -e "0,$(( right - width - border )),$(( bottom - height - border )),-1,-1" || return 1
    # For diagnosing a window that ended up elsewhere.
    sleep 1
    { echo "area left=$left top=$top right=$right bottom=$bottom"; wmctrl -lG; } >"$repo/publish/windows.log" || true
}

# Sets a [General] on/off setting of a BepInEx config to true, adding it if the mod has not yet.
turn_on() {
    local config="$1" key="$2"
    if grep -q "^$key = true" "$config"; then return; fi
    if grep -q "^$key = " "$config"; then
        sed -i "s/^$key = .*/$key = true/" "$config"
    else
        sed -i "/^\[General\]/a $key = true" "$config"
    fi
    echo "Switched on $key in $config"
}

# Ends the server once no game has run here for a while and nobody is connected, such as a friend
# on the network. Waits for a first game, and gives up when the server is stopped another way.
stop_server_after_games() {
    local server="$1" seen=0 idle=0
    sleep 5
    while pgrep -xf -- "$server" >/dev/null; do
        if game_running; then
            seen=1 idle=0
        elif (( seen )) && ! anyone_connected; then
            idle=$(( idle + 1 ))
            if (( idle * 2 >= ${CLOSE_GRACE:-15} )); then
                step "Both games are closed: stopping the server"
                pkill -TERM -xf -- "$server" || true
                return
            fi
        else
            idle=0
        fi
        sleep 2
    done
}

game_running() { [[ -n "$(game_pids)" ]]; }
anyone_connected() { [[ -n "$(ss -Htn state established "sport = :$PORT" 2>/dev/null)" ]]; }
port_open() { (exec 3<>"/dev/tcp/127.0.0.1/$PORT") 2>/dev/null; }
step() { printf '\n==> %s\n' "$*"; }
die() { printf 'coop-test: %s\n' "$*" >&2; exit 1; }

main "$@"
exit
