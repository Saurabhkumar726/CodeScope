#!/usr/bin/env bash
set -euo pipefail

echo "CodeScope Local Setup"

if [ ! -f ".env" ]; then
  PASSWORD=$(openssl rand -base64 24 | tr '/+' '_-' | tr -d '=')
  cat > .env <<EOF
POSTGRES_DB=codescope
POSTGRES_USER=codescope
POSTGRES_PASSWORD=${PASSWORD}
EOF
  echo "Created .env with a generated PostgreSQL password."
else
  echo ".env already exists; leaving unchanged."
fi

if command -v docker >/dev/null 2>&1; then
  echo "Docker detected. Run 'docker compose up -d' to start the full isolated stack."
else
  echo "Docker not found. You can run locally with .NET 10 SDK using SQLite."
fi
