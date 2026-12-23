FROM node:22-alpine
WORKDIR /app
COPY cloud-relay/package.json ./package.json
RUN npm install --omit=dev
COPY cloud-relay/server.js ./server.js
ENV NODE_ENV=production
EXPOSE 8080
CMD ["node", "server.js"]
