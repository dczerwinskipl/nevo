# syntax=docker/dockerfile:1
# Build context: the repository root.

FROM node:24-bookworm AS web
WORKDIR /repo/examples/BookingSystem/web
COPY web/iam/vendor /repo/web/iam/vendor
COPY examples/BookingSystem/web/package.json examples/BookingSystem/web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY examples/BookingSystem/web ./
RUN npm run build

# The booking UI: static files, config.json and reverse proxy to the three services.
FROM nginx:1.29-alpine AS ui
COPY --from=web /repo/examples/BookingSystem/web/dist /usr/share/nginx/html
ENV IDENTITY_URL="https://localhost:7204"
COPY examples/BookingSystem/docker/ui.conf /etc/nginx/templates/default.conf.template
COPY examples/BookingSystem/docker/ui.inc /etc/nginx/booking.inc

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS sdk
WORKDIR /repo
COPY Directory.Build.props Directory.Packages.props ./
COPY src ./src
COPY examples/BookingSystem ./examples/BookingSystem

FROM sdk AS publish-identity
RUN --mount=type=cache,target=/root/.nuget/packages dotnet publish examples/BookingSystem/NEvo.Booking.Identity.Api -c Release -o /app --nologo -v q

FROM sdk AS publish-rooms
RUN --mount=type=cache,target=/root/.nuget/packages dotnet publish examples/BookingSystem/NEvo.Booking.RoomManagement.Service -c Release -o /app --nologo -v q

FROM sdk AS publish-availability
RUN --mount=type=cache,target=/root/.nuget/packages dotnet publish examples/BookingSystem/NEvo.Booking.Availability.Service -c Release -o /app --nologo -v q

FROM sdk AS publish-reservations
RUN --mount=type=cache,target=/root/.nuget/packages dotnet publish examples/BookingSystem/NEvo.Booking.Reservations.Service -c Release -o /app --nologo -v q

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS identity
WORKDIR /app
COPY --from=publish-identity /app ./
USER app
EXPOSE 7204
ENTRYPOINT ["dotnet", "NEvo.Booking.Identity.Api.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS rooms
WORKDIR /app
COPY --from=publish-rooms /app ./
USER app
EXPOSE 7211
ENTRYPOINT ["dotnet", "NEvo.Booking.RoomManagement.Service.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS availability
WORKDIR /app
COPY --from=publish-availability /app ./
USER app
EXPOSE 7212
ENTRYPOINT ["dotnet", "NEvo.Booking.Availability.Service.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS reservations
WORKDIR /app
COPY --from=publish-reservations /app ./
USER app
EXPOSE 7213
ENTRYPOINT ["dotnet", "NEvo.Booking.Reservations.Service.dll"]
