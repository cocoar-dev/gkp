# Assistants

Claude and other assistants can ask the catalog while you talk to them: *“Christmas Eve, after 6 pm: where can we still get something to eat?”* They use your sign-in, see what you may see, and can change nothing.

<p>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="img/connect-dark.webp">
  <img src="img/connect-light.webp" alt="The page to connect an assistant, with its address and an example of a question">
</picture>
</p>

## Connect one

The page **Connect** has the address and the steps for each program. For Claude Code it is one command:

```sh
claude mcp add --transport http gkp https://catalog.example/mcp
```

The browser opens for the sign-in the first time. You never give the assistant a password. An assistant that runs somewhere on the internet, such as Claude on the web, needs a catalog that can be reached from there.

An administrator sees the connections and can [end them](administration.md#people-and-services).

## What they can ask

They speak the [Model Context Protocol](https://modelcontextprotocol.io) at `/mcp` (Streamable HTTP, without sessions):

| Tool | Answer |
|---|---|
| `search_places` | Places by name, kind, address or area, and which of them are open at a moment |
| `get_place` | What is known about a place, and what is not |
| `get_opening_hours` | When a place is open, day by day, and whether it is at a moment |
| `list_categories` | The categories, groups and features that the search accepts |
| `get_coverage` | The regions and sources of the catalog, and how old they are |

The answers also say what is *not* known, so that an assistant does not take an unknown hour for a closed door.

## Set up the sign-in for assistants

`/mcp` takes bearer tokens only, never the session of the user interface. A client without a token learns from the answer where to sign in: `/.well-known/oauth-protected-resource/mcp` names `Auth__Authority`, the address of `/mcp` and the scopes to ask for.

| Setting | Meaning |
|---|---|
| `Auth__Agents__Address` | The address of `/mcp` as assistants reach it, such as `https://catalog.example/mcp`. A token issued for it opens `/mcp` and nothing else. Without this setting they need a token for `Auth__Audience`. |
| `Auth__Agents__Scope` | The scopes for assistants. Without it those of `Auth__Scope`. |

The identity provider has to

- publish its metadata, support PKCE with `S256`, and either let clients register themselves or know them already,
- let these clients ask for the scopes, and put the permission into the access token,
- issue the token for the address that the client sends as `resource` ([RFC 8707](https://www.rfc-editor.org/rfc/rfc8707)), or for `Auth__Audience`.

A service account sends the token it got from the provider.

In development without a provider, `/mcp` serves this computer only and needs the header `X-GKP-Request: 1`:

```sh
npx @modelcontextprotocol/inspector --cli http://localhost:5180/mcp --transport http --header "X-GKP-Request: 1" --method tools/list
```
