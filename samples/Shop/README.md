# Sample shop

Sends an STK Push and shows whether it was paid. It uses Safaricom's public sandbox pay bill, so no real money moves.

1. Create a sandbox app on the [Daraja portal](https://developer.safaricom.co.ke) and copy its consumer key and secret.
2. Give your computer a public HTTPS address with a tunnel, for example `cloudflared tunnel --url http://localhost:5080`.
3. Save your settings. They go in your user profile, not in this folder, so they cannot be committed by accident.

   ```bash
   cd samples/Shop
   dotnet user-secrets set "Mpesa:ConsumerKey" "your key"
   dotnet user-secrets set "Mpesa:ConsumerSecret" "your secret"
   dotnet user-secrets set "Mpesa:Callbacks:BaseUrl" "https://your-tunnel-address"
   dotnet user-secrets set "Mpesa:Callbacks:Secret" "$(openssl rand -hex 24)"
   ```

4. Run it and send yourself a prompt:

   ```bash
   dotnet run --environment Development --urls http://localhost:5080
   curl -X POST http://localhost:5080/checkout -H "Content-Type: application/json" -d '{"phone":"0712345678","amount":1}'
   curl http://localhost:5080/orders/THE-ID-YOU-GOT
   ```
