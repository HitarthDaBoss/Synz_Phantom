#!/bin/bash
# ==============================================================================
# install.sh — Synz Phantom Daemon Installer
# ==============================================================================
#
# Run this script with root privileges to install Synz Phantom as a
# background systemd service.
#
# Usage: sudo ./install.sh
#
# ==============================================================================

set -e

if [ "$EUID" -ne 0 ]; then
  echo "❌ Please run as root (sudo ./install.sh)"
  exit 1
fi

echo "==================================================================="
echo "  Installing Synz Phantom Daemon..."
echo "==================================================================="

# 1. Create directories
echo "📁 Creating directories..."
mkdir -p /opt/synz-phantom/bin
mkdir -p /opt/synz-phantom/models
mkdir -p /etc/synz-phantom
mkdir -p /var/lib/synz-phantom

# 2. Copy binaries and config
echo "📦 Copying files..."
# Assuming we are running this from the build/deploy directory
cp ../build/synz_interceptor /opt/synz-phantom/bin/
# Also need to ensure the eBPF object is accessible
cp ../ebpf/synz_xdp.o /opt/synz-phantom/bin/

if [ ! -f /etc/synz-phantom/synz-phantom.conf ]; then
    cp synz-phantom.conf /etc/synz-phantom/
    echo "   Installed default configuration at /etc/synz-phantom/synz-phantom.conf"
else
    echo "   Configuration already exists, skipping to prevent overwrite."
fi

cp synz-phantom.service /etc/systemd/system/

# 3. Setup permissions
echo "🔒 Setting permissions..."
chmod 755 /opt/synz-phantom/bin/synz_interceptor
chmod 644 /etc/systemd/system/synz-phantom.service
chmod 600 /etc/synz-phantom/synz-phantom.conf

# 4. Systemd reload and enable
echo "⚙️  Configuring systemd..."
systemctl daemon-reload
systemctl enable synz-phantom

echo "==================================================================="
echo "✅ Synz Phantom Daemon Installed Successfully!"
echo ""
echo "Next steps:"
echo "1. Place your trained ONNX model at: /opt/synz-phantom/models/synz_phantom.onnx"
echo "2. Edit configuration: nano /etc/synz-phantom/synz-phantom.conf"
echo "3. Start the service: sudo systemctl start synz-phantom"
echo "4. View logs: sudo journalctl -u synz-phantom -f"
echo "==================================================================="
