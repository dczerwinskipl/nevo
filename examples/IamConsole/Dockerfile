# syntax=docker/dockerfile:1
# Build context: the repository root.

FROM node:24-bookworm AS web
WORKDIR /web
COPY web/iam/package.json web/iam/package-lock.json ./
COPY web/iam/vendor ./vendor
RUN npm ci --no-audit --no-fund
COPY web/iam ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS host
WORKDIR /repo
COPY Directory.Build.props Directory.Packages.props ./
COPY src ./src
COPY examples/IamConsole/NEvo.IamConsole.Host ./examples/IamConsole/NEvo.IamConsole.Host
COPY examples/BookingSystem/NEvo.Booking.Identity.Api ./examples/BookingSystem/NEvo.Booking.Identity.Api
COPY --from=web /web/dist ./web/iam/dist
RUN --mount=type=cache,target=/root/.nuget/packages dotnet publish examples/IamConsole/NEvo.IamConsole.Host -c Release -o /app --nologo -v q

# The identity provider with its login pages and API.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS iam
WORKDIR /app
COPY --from=host /app ./
RUN mkdir /data && chown app /data
USER app
ENV ConnectionStrings__Identity="Data Source=/data/iam.db" Urls="https://+:7443"
EXPOSE 7443
ENTRYPOINT ["dotnet", "NEvo.IamConsole.Host.dll"]

# The admin console: static files that talk to an IAM somewhere else.
FROM nginx:1.29-alpine AS admin
COPY --from=web /web/dist/admin /usr/share/nginx/html
ENV IAM_URL="https://\$host:7443"
# Where that IAM has mapped its management API.
ENV IAM_API_PATH="/iam"
COPY examples/IamConsole/docker/console.conf /etc/nginx/templates/default.conf.template
COPY examples/IamConsole/docker/console.inc /etc/nginx/console.inc
