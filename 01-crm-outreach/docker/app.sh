#!/bin/bash
# Deploy GECO.CRM application stack.
set -e

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"

echo "==> Git pull..."
cd "$REPO_DIR"
git pull origin master

echo "==> Build e aggiornamento geco-crm..."
cd "$SCRIPT_DIR"
docker compose -f docker-compose.yml build --no-cache
docker compose -f docker-compose.yml up -d

echo "==> Done. Stato container:"
docker ps --filter "name=geco-crm"
