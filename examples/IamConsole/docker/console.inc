root /usr/share/nginx/html;
# Another site must not draw the console in a frame and lead a click.
add_header Content-Security-Policy "frame-ancestors 'self'";
location = /config.json {
  default_type application/json;
  return 200 '{"authority":"$iam","clientId":"iam-admin","apiBasePath":"$iam_api_path"}';
}
location / { try_files $uri /index.html; }
