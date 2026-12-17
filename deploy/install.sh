#!/bin/bash
set -euo pipefail
ip=$1
[[ $ip =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]]
mysql globalsuccess_db -e 'SELECT user_id FROM Users LIMIT 0; SELECT message_id FROM Messages LIMIT 0;'
mysql globalsuccess_db < CommunityPosts.sql
if ! test -x /snap/bin/certbot; then snap install --classic certbot; fi
/snap/bin/certbot certonly --non-interactive --agree-tos --register-unsafely-without-email \
  --standalone --preferred-profile shortlived --ip-address "$ip" --cert-name nt106 --keep-until-expiring
id nt106 >/dev/null 2>&1 || useradd --system --home-dir /var/lib/nt106 --shell /usr/sbin/nologin nt106
install -d -m 750 -g nt106 /etc/nt106 /etc/nt106/tls /opt/nt106
install -d -m 750 -o nt106 -g nt106 /var/lib/nt106/wwwroot
umask 077
if [[ ! -s /etc/nt106/jwt.env ]]; then
    printf 'JwtSettings__SecretKey=%s\n' "$(openssl rand -hex 48)" > /etc/nt106/jwt.env
fi
python3 -c 'import json; json.load(open("settings.json"))'
install -m 640 -g nt106 settings.json /etc/nt106/api.json
cat >/etc/letsencrypt/renewal-hooks/deploy/nt106 <<'HOOK'
#!/bin/bash
set -eu
[[ "$RENEWED_LINEAGE" == /etc/letsencrypt/live/nt106 ]] || exit 0
for file in fullchain.pem chain.pem privkey.pem; do
    install -m 640 -g nt106 "$RENEWED_LINEAGE/$file" /etc/nt106/tls/
done
if [[ -z "${INITIAL_SETUP:-}" ]]; then
    systemctl restart nt106-Api nt106-SocketServer
fi
HOOK
chmod 700 /etc/letsencrypt/renewal-hooks/deploy/nt106
INITIAL_SETUP=1 RENEWED_LINEAGE=/etc/letsencrypt/live/nt106 /etc/letsencrypt/renewal-hooks/deploy/nt106
release=$(mktemp -d /opt/nt106/release-XXXXXXXX)
chmod 750 "$release"
chgrp nt106 "$release"
for app in Api SocketServer; do
    cp -R "$app" "$release/"
    chown -R root:nt106 "$release/$app"
    chmod -R u=rwX,g=rX,o= "$release/$app"
    chmod 750 "$release/$app/GlobalSuccess.$app"
done
ln -sfn /etc/nt106/api.json "$release/Api/appsettings.Production.json"
# Keep uploads outside the binaries across releases.
mkdir -p "$release/Api/wwwroot"
install -d -m 750 -o nt106 -g nt106 /var/lib/nt106/wwwroot/uploads
ln -s /var/lib/nt106/wwwroot/uploads "$release/Api/wwwroot/uploads"
chmod 750 "$release/Api/wwwroot"
chgrp nt106 "$release/Api/wwwroot"
cat >/etc/systemd/system/nt106-Api.service <<'UNIT'
[Unit]
Description=NT106 API
After=network-online.target mysql.service

[Service]
User=nt106
WorkingDirectory=/opt/nt106/current/Api
ExecStart=/opt/nt106/current/Api/GlobalSuccess.Api
Environment=ASPNETCORE_ENVIRONMENT=Production NT106_TLS_DIR=/etc/nt106/tls
EnvironmentFile=/etc/nt106/jwt.env
AmbientCapabilities=CAP_NET_BIND_SERVICE
Restart=on-failure
RestartSec=5
NoNewPrivileges=yes
PrivateTmp=true
ProtectSystem=strict
ReadWritePaths=/var/lib/nt106

[Install]
WantedBy=multi-user.target
UNIT
cat >/etc/systemd/system/nt106-SocketServer.service <<'UNIT'
[Unit]
Description=NT106 private chat
After=nt106-Api.service

[Service]
User=nt106
WorkingDirectory=/opt/nt106/current/SocketServer
ExecStart=/opt/nt106/current/SocketServer/GlobalSuccess.SocketServer
Environment=NT106_TLS_DIR=/etc/nt106/tls
EnvironmentFile=/etc/nt106/jwt.env
Restart=on-failure
RestartSec=5
NoNewPrivileges=yes
PrivateTmp=true
ProtectSystem=strict

[Install]
WantedBy=multi-user.target
UNIT
chmod 644 /etc/systemd/system/nt106-{Api,SocketServer}.service
ln -sfn "$release" /opt/nt106/current
systemctl daemon-reload
systemctl enable nt106-Api nt106-SocketServer
systemctl restart nt106-Api nt106-SocketServer
curl -fsS --retry 10 --retry-delay 2 --retry-connrefused --connect-to "$ip:443:127.0.0.1:443" "https://$ip/health/ready"
timeout 10 openssl s_client -connect 127.0.0.1:8443 -verify_ip "$ip" -verify_return_error </dev/null >/dev/null
echo "NT106 ready"
