FROM node:26-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN --mount=type=cache,target=/root/.npm \
    NODE_OPTIONS=--dns-result-order=ipv4first \
    npm ci --no-audit --no-fund --loglevel=http --maxsockets=5 --fetch-timeout=30000 --fetch-retries=2
COPY . .
# "production" is the real thing. The demo stack passes "production,demo", which puts the seeded accounts on the sign-in page.
ARG CONFIGURATION=production
RUN npm run build -- --configuration "$CONFIGURATION"

FROM nginx:alpine
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY nginx/security-headers.conf /etc/nginx/snippets/security-headers.conf
COPY --from=build /app/dist/frontend/browser /usr/share/nginx/html
EXPOSE 80