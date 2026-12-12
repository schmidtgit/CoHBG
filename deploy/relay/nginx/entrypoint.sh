#!/bin/sh
# Serves the domain over http (Let's Encrypt's challenge, and a redirect to https) and, once certbot has the
# certificate, over https in front of the relay. Checks for the first certificate every minute and reloads every 6
# hours for renewed ones, so nothing has to be done by hand.
set -eu

cert="/etc/letsencrypt/live/$RELAY_DOMAIN/fullchain.pem"

render() {
    envsubst '${RELAY_DOMAIN}' < "/etc/nginx/relay/$1.conf.template" > "/etc/nginx/conf.d/$1.conf"
}

rm -f /etc/nginx/conf.d/*.conf
render http
if [ -f "$cert" ]; then
    render https
else
    echo "No certificate for $RELAY_DOMAIN yet: http only until certbot has one."
fi

(
    minutes=0
    while :; do
        sleep 60
        minutes=$((minutes + 1))
        if [ ! -f /etc/nginx/conf.d/https.conf ] && [ -f "$cert" ]; then
            render https
            echo "Certificate for $RELAY_DOMAIN found: serving https."
            nginx -s reload
        elif [ $((minutes % 360)) -eq 0 ]; then
            nginx -s reload
        fi
    done
) &

exec nginx -g 'daemon off;'
