root /usr/share/nginx/html;
location = /config.json {
  default_type application/json;
  return 200 '{"authority":"$iam","clientId":"iam-admin"}';
}
location / { try_files $uri /index.html; }
