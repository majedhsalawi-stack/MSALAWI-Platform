FROM node:22-alpine AS build
WORKDIR /app
COPY source/Presentation/Web/package.json ./
RUN npm install --no-fund
COPY source/Presentation/Web/ ./
ARG VITE_WORKSPACE_MODE=demo
ARG VITE_OIDC_AUTHORITY
ARG VITE_OIDC_CLIENT_ID
ARG VITE_OIDC_SCOPE
ENV VITE_WORKSPACE_MODE=$VITE_WORKSPACE_MODE VITE_OIDC_AUTHORITY=$VITE_OIDC_AUTHORITY VITE_OIDC_CLIENT_ID=$VITE_OIDC_CLIENT_ID VITE_OIDC_SCOPE=$VITE_OIDC_SCOPE
RUN npm run build

FROM nginx:alpine
COPY deployment/web/demo.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 8080
