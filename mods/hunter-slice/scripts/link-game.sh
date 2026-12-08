#!/bin/sh
# Replaces the mod's files in the game directory with symlinks into this repository (except the C# plugin).
set -eu

MOD_DIR=$(cd "$(dirname "$0")/.." && pwd)
GAME_DIR=${MHWILDS_DIR:-"$HOME/.local/share/Steam/steamapps/common/MonsterHunterWilds"}
BACKUP_DIR="$GAME_DIR/hunter_slice_backup/$(date +%Y%m%d-%H%M%S)"

if [ ! -d "$GAME_DIR/reframework" ]; then
    echo "No reframework folder in $GAME_DIR (set MHWILDS_DIR)" >&2
    exit 1
fi

link() {
    rel=$1
    src="$MOD_DIR/$rel"
    dst="$GAME_DIR/$rel"
    if [ -L "$dst" ]; then
        rm "$dst"
    elif [ -e "$dst" ]; then
        mkdir -p "$BACKUP_DIR/$(dirname "$rel")"
        mv "$dst" "$BACKUP_DIR/$rel"
        echo "backup: $rel -> $BACKUP_DIR/$rel"
    fi
    mkdir -p "$(dirname "$dst")"
    ln -s "$src" "$dst"
    echo "linked: $rel"
}

link reframework/autorun/hunter_slice.lua
link reframework/autorun/hunter_slice
link reframework/fonts/hunter_slice
link reframework/images/hunter_slice
link reframework/data/hunter_slice/maps
