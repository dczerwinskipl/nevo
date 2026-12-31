root /usr/share/nginx/html;
# Another site must not draw the booking UI in a frame and lead a click.
add_header Content-Security-Policy "frame-ancestors 'self'";

# Resolve the shared host network on each request so services can be stopped and started without restarting the UI.
resolver 127.0.0.11 valid=5s ipv6=off;

proxy_http_version 1.1;
proxy_set_header Host $http_host;
proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
proxy_set_header X-Forwarded-Proto $scheme;
proxy_connect_timeout 5s;
proxy_send_timeout 20s;
proxy_read_timeout 20s;

location = /config.json {
  default_type application/json;
  return 200 '{"authority":"$identity","clientId":"booking"}';
}

location ~ ^/api/room-management(/|$) {
  set $upstream http://network:7211;
  proxy_pass $upstream;
}

location ~ ^/api/availability(/|$) {
  set $upstream http://network:7212;
  proxy_pass $upstream;
}

location ~ ^/api/reservations(/|$) {
  set $upstream http://network:7213;
  proxy_pass $upstream;
}

location = /api {
  return 404;
}

location /api/ {
  return 404;
}

# Messages between the services stay between them.
location = /internal {
  return 404;
}

location /internal/ {
  return 404;
}

location / {
  try_files $uri /index.html;
}
