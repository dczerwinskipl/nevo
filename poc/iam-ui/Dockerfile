# syntax=docker/dockerfile:1
# Build context: the repository root. docker build -f poc/iam-ui/Dockerfile -t nevo-iam-poc .

FROM node:24-bookworm AS web
WORKDIR /web
COPY poc/iam-ui/web/package.json poc/iam-ui/web/package-lock.json ./
COPY poc/iam-ui/web/vendor ./vendor
RUN npm ci --no-audit --no-fund
COPY poc/iam-ui/web ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS packages
WORKDIR /repo
COPY Directory.Build.props Directory.Packages.props ./
COPY src ./src
COPY poc/iam-ui ./poc/iam-ui
COPY examples/ExampleApp/NEvo.ExampleApp.Identity.Api ./examples/ExampleApp/NEvo.ExampleApp.Identity.Api
COPY --from=web /web/dist ./poc/iam-ui/web/dist
RUN --mount=type=cache,target=/repo/poc/iam-ui/.nuget bash poc/iam-ui/pack.sh && dotnet publish poc/iam-ui/host -c Release -o /app --nologo -v q

# The identity provider with its login pages and API.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS iam
WORKDIR /app
COPY --from=packages /app ./
RUN mkdir /data && chown app /data
USER app
ENV ConnectionStrings__Identity="Data Source=/data/iam.db" Urls="https://+:7443"
EXPOSE 7443
ENTRYPOINT ["dotnet", "host.dll"]

# The admin console: static files that talk to an IAM somewhere else.
FROM nginx:1.29-alpine AS admin
COPY --from=web /web/dist/admin /usr/share/nginx/html
ENV IAM_URL="https://\$host:7443"
COPY poc/iam-ui/admin-nginx.conf /etc/nginx/templates/default.conf.template
COPY poc/iam-ui/admin-nginx.inc /etc/nginx/console.inc
