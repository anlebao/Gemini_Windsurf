#!/bin/sh
# Patch /etc/nginx/conf.d/vanan.conf inside vanan-nginx-1:
# insert `location /guard/_framework/` (no limits) after each `/_framework/` block
# within the @@EXT_DOMAIN_*:timlathay.com@@ section (covers timlathay + wildcard).
set -e
CONF=/etc/nginx/conf.d/vanan.conf
awk '
/@@EXT_DOMAIN_START:timlathay.com@@/ { inext=1 }
/@@EXT_DOMAIN_END:timlathay.com@@/   { inext=0 }
{
  if (inext && $0 ~ /location \/_framework\/ \{/) { infw=1; depth=0 }
  if (infw) {
    opens=gsub(/\{/,"{"); closes=gsub(/\}/,"}")
    depth += opens - closes
    print
    if (depth==0) {
      print ""
      print "    # GuardApp PWA: /guard/_framework/* bypass rate/conn limits (WASM boot"
      print "    # fires ~80 parallel fetches; limit_conn counts HTTP/2 streams -> 429)."
      print "    location /guard/_framework/ {"
      print "        proxy_pass         http://10.148.0.4:80;"
      print "        proxy_http_version 1.1;"
      print "        proxy_set_header   Host $host;"
      print "        proxy_set_header   X-Real-IP $remote_addr;"
      print "        proxy_set_header   X-Forwarded-For $proxy_add_x_forwarded_for;"
      print "        proxy_set_header   X-Forwarded-Proto $scheme;"
      print "        proxy_buffering    off;"
      print "        proxy_read_timeout 120s;"
      print "        proxy_send_timeout 120s;"
      print "    }"
      infw=0
    }
    next
  }
  print
}
' "$CONF" > "$CONF.new"
grep -c "location /guard/_framework/" "$CONF.new"
mv "$CONF.new" "$CONF"
nginx -t && nginx -s reload && echo "RELOADED OK"
