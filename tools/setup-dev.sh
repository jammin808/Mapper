#!/usr/bin/env bash
# A PlayMap build and test machine (Ubuntu 24.04, run as root; safe to run again): the .NET 10 SDK, headless OpenGL (Mesa
# llvmpipe under Xvfb), FFmpeg 9.0's shared libraries in /opt/ffmpeg9, DXC's compiler for the shader worker in /opt/dxc (the one
# file libdxcompiler.so of DXC v1.9.2609's Linux release, the archive and the file held to the Linux job's hashes), and a sound
# stack (PulseAudio, sox) so audio capture runs against a real device. `tools/setup-dev.sh` installs; `tools/setup-dev.sh start`
# also starts the display and the sound card for this session and prints the variables the tests read. PulseAudio pulls Ubuntu's
# FFmpeg and with it libva, which a bare machine (and CI) lacks: `tools/without-libs.sh <command>` runs one command as on such a
# machine.
set -euo pipefail

FFMPEG_DIR=/opt/ffmpeg9
# The release the CI jobs pin (its GPL shared build: libraries and the encoders the tests make media with), held to its hash.
FFMPEG_URL="https://github.com/BtbN/FFmpeg-Builds/releases/download/autobuild-2026-09-30-13-08/ffmpeg-n9.0.2-17-g2a571b6068-linux64-gpl-shared-9.0.tar.xz"
FFMPEG_SHA256=01a9764d0b5364b66cfeb4617557c64321b0e232e172ec73f0a701c5f7694326
DXC_DIR=/opt/dxc
DXC_URL="https://github.com/microsoft/DirectXShaderCompiler/releases/download/v1.9.2609/linux_dxc_2026_09_28.x86_x64.tar.gz"
DXC_ARCHIVE_SHA256=96faadc7f5c282d2ffda49804beb4c3ee38127bc252b723234e3c5cdf7aa39a1
DXC_SO_SHA256=d40e4a7b3b46490313f4bfd08101946483a673831b3ea65c93d746de1c2f9216

install() {
  export DEBIAN_FRONTEND=noninteractive
  apt-get update -qq
  apt-get install -y -qq --no-install-recommends \
    dotnet-sdk-10.0 \
    xvfb libgl1-mesa-dri libegl1 libgles2 libgl1 libglx-mesa0 libglfw3 libfontconfig1 fonts-dejavu-core \
    pulseaudio pulseaudio-utils sox libsox-fmt-base alsa-utils \
    curl xz-utils ca-certificates
  if [ ! -e "$FFMPEG_DIR/lib/libavcodec.so" ]; then
    local tmp
    tmp=$(mktemp -d)
    curl -sSfL -o "$tmp/ff.tar.xz" "$FFMPEG_URL"
    echo "$FFMPEG_SHA256  $tmp/ff.tar.xz" | sha256sum -c -
    mkdir -p "$FFMPEG_DIR"
    tar -xJf "$tmp/ff.tar.xz" -C "$FFMPEG_DIR" --strip-components=1
    rm -rf "$tmp"
  fi
  if [ ! -e "$DXC_DIR/libdxcompiler.so" ]; then
    local dxc
    dxc=$(mktemp -d)
    curl -sSfL -o "$dxc/dxc.tar.gz" "$DXC_URL"
    echo "$DXC_ARCHIVE_SHA256  $dxc/dxc.tar.gz" | sha256sum -c -
    mkdir -p "$DXC_DIR"
    tar -xzf "$dxc/dxc.tar.gz" -C "$DXC_DIR" --strip-components=2 ./lib/libdxcompiler.so
    rm -rf "$dxc"
  fi
  echo "$DXC_SO_SHA256  $DXC_DIR/libdxcompiler.so" | sha256sum -c -
}

# The display the GL tests draw on (:99) and a sound card with one virtual output (playmap_test) whose monitor is the input the
# audio tests capture from.
start() {
  if ! pgrep -f "^Xvfb :99( |$)" >/dev/null; then
    (Xvfb :99 -screen 0 1920x1080x24 >/dev/null 2>&1 &)
  fi
  if ! pactl info >/dev/null 2>&1; then
    pulseaudio -D --exit-idle-time=-1 2>/dev/null || true
    for _ in 1 2 3 4 5 6 7 8 9 10; do pactl info >/dev/null 2>&1 && break; sleep 0.5; done
  fi
  if ! pactl list short sinks | grep -q playmap_test; then
    pactl load-module module-null-sink sink_name=playmap_test sink_properties=device.description=PlayMapTest >/dev/null
  fi
  pactl set-default-sink playmap_test
  echo "export DISPLAY=:99 PLAYMAP_FFMPEG_DIR=$FFMPEG_DIR/lib PLAYMAP_DXC_DIR=$DXC_DIR PLAYMAP_TEST_AUDIO=pulse:playmap_test.monitor"
}

install
if [ "${1:-}" = "start" ]; then
  start
fi
