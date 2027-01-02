Feature: Command-line model providers

  Rule: A model id names one provider, and only that provider gets the turn

    Scenario Outline: No picker entry resolves to another provider's client
      Given the Antigravity program is signed in on this machine
      And Ollama has the model "qwen/qwen3:8b"
      And the custom OpenAI server from <place> lists the models "qwen/qwen3, llama3, anthropic/claude-sonnet-4.5, ollama/qwen/qwen3:8b, codex-cli/gpt-5.4, intochat/deep, auto"
      And <cluster>
      And every cloud provider is connected
      When the model picker is read
      Then the picker lists models of "openrouter, openai, anthropic, google, antigravity, ollama"
      And every listed model resolves to the client of the provider that lists it
      And every IntoChat route resolves to the model that it names

      Examples:
        | place             | cluster                                                                                             |
        | the configuration | no IntoChat cluster is connected                                                                    |
        | Settings          | no IntoChat cluster is connected                                                                    |
        | Settings          | the IntoChat cluster lists the models "deepseek-v4-flash, muse-glimmer-1.5-uncensored, house-model" |

    Scenario Outline: Auto asks a custom OpenAI server for a model that it lists
      Given the assistant runs with its real model clients
      And the custom OpenAI server from <place> lists the models "qwen/qwen3, llama3"
      When only the "openai" provider is connected
      Then the "Medium" role resolves to the client of "openai"
      And the "Medium" role resolves to the model "llama3"

      Examples:
        | place             |
        | the configuration |
        | Settings          |

    Scenario Outline: A direct request from an app goes to the custom OpenAI server, as a chat turn does
      Given the assistant runs with its real model clients
      And the custom OpenAI server from <place> lists the models "qwen/qwen3, llama3"
      When only the "openai" provider is connected
      And an app asks the assistant directly for the <wanted>
      Then the answer is "pong"
      And the custom OpenAI server was asked for the model "<model>"

      Examples:
        | place             | wanted             | model      |
        | Settings          | "Light" role       | llama3     |
        | Settings          | model "qwen/qwen3" | qwen/qwen3 |
        | the configuration | "Light" role       | llama3     |

    Scenario: A direct request from an app uses the model that the owner has chosen
      Given the assistant runs with its real model clients
      And the custom OpenAI server from Settings lists the models "qwen/qwen3, llama3"
      When only the "openai" provider is connected
      And the owner has saved the model "qwen/qwen3"
      And an app asks the assistant directly for the "Light" role
      Then the custom OpenAI server was asked for the model "qwen/qwen3"

    Scenario Outline: A model that only the IntoChat cluster has is refused when no cluster is connected
      Given the assistant runs with its real model clients
      And every cloud provider is connected
      When the owner has saved the model "<saved>"
      Then the picker does not list "<saved>"
      And a turn is refused because "none is connected"

      Examples:
        | saved                       |
        | intochat/uncensored         |
        | deepseek-v4-flash           |
        | muse-glimmer-1.5-uncensored |

    Scenario Outline: A saved model id from before the prefixes still resolves
      Given the Antigravity program is signed in on this machine
      When the owner has saved the model "<saved>"
      Then the picker marks "<id>" as the chosen model
      And a turn resolves to the client of "<provider>" as "<id>"

      Examples:
        | saved                | id                              | provider    |
        | gemini-4-neon-low    | antigravity/gemini-4-neon-low   | antigravity |
        | antigravity/neon     | antigravity/gemini-4-neon-low   | antigravity |
        | carbon               | antigravity/gemini-4-carbon-low | antigravity |
        | gemini-helium-low    | antigravity/gemini-helium-low   | antigravity |
        | claude-sonnet-4-6    | claude-sonnet-4-6               | anthropic   |
        | claude-opus-4-6      | claude-opus-4-6                 | anthropic   |
        | gpt-5.4              | gpt-5.4                         | openai      |
        | gemini-2.5-pro       | gemini-2.5-pro                  | google      |
        | gemini-2.5-flash     | gemini-2.5-flash                | google      |

    Scenario Outline: A command-line model without a client is refused, not sent elsewhere
      Given the assistant runs with its real model clients
      When the owner has saved the model "<saved>"
      Then a turn is refused because "<reason>"

      Examples:
        | saved             | reason          |
        | codex-cli/gpt-5.4 | Codex CLI       |
        | codex-cli         | Codex CLI       |
        | o4-mini-codex     | Codex CLI       |
        | claude-cli/sonnet | Claude Code CLI |
        | claude-cli        | Claude Code CLI |
        | gemini-cli/pro    | Gemini CLI      |

    Scenario: A role bound to a command-line model without a client is not handed to another provider
      Given the assistant runs with its real model clients
      And every cloud provider is connected
      When the owner binds the "Hard" role to "claude-cli/opus"
      Then the "Hard" role reads as not ready
      And a "Hard" turn is refused because "Claude Code CLI"

  Rule: The model list shows only what works

    Scenario: Model cards without a client are not shown
      Given the assistant runs with its real model clients
      When the model cards are read
      Then the cards of "Antigravity" are shown
      And no card of "ClaudeCli, CodexCli" is shown
      And no command-line card has the Tools ability

    Scenario: The Antigravity models say what they can do
      Given the Antigravity program is signed in on this machine
      When the model picker is read
      Then every "antigravity" model has the subtitle "Text only, no attachments"

    Scenario: Auto uses the Antigravity models when nothing else is connected
      Given the Antigravity program is signed in on this machine
      When the model picker is read
      Then the "Medium" role resolves to the client of "antigravity"
      And the "Vision" role reads as not ready

    Scenario: With the switch off no command-line provider is listed or started
      Given command-line providers are switched off
      And the Antigravity program is signed in on this machine
      When the owner has saved the model "gemini-4-neon-low"
      Then the picker lists no "antigravity" provider
      And no command-line card is shown
      And a turn is refused because "switched off"
      And the Antigravity program was never started

    Scenario: With no Ollama model found none is listed
      Given the assistant runs with its real model clients
      When the owner switches Ollama on
      Then the "ollama" provider lists no models
      And the "Medium" role reads as not ready

  Rule: A model without the Tools ability gets no tools

    Scenario Outline: Tools follow the ability of the model
      Given the owner has chosen the model "<model>"
      When the owner asks "Switch to dark mode"
      Then the model got <tools>

      Examples:
        | model                         | tools     |
        | gpt-4.1                       | tools     |
        | deepseek-v4-flash             | tools     |
        | antigravity/gemini-4-neon-low | no tools  |
        | antigravity/some-new-model    | no tools  |
        | gemini-4-neon-low             | no tools  |
        | jev-latest                    | no tools  |

    Scenario Outline: A cluster model is judged by what the cluster reports
      Given the IntoChat cluster lists the models "<model>" with the capabilities "<reported>"
      And the owner has chosen the model "<model>"
      When the owner asks "Switch to dark mode"
      Then the model got <tools>

      Examples:
        | model             | reported         | tools    |
        | house-model       | chat, tools      | tools    |
        | house-model       | chat             | no tools |
        | flux-schnell      | image_generation | no tools |
        | deepseek-v4-flash | chat             | no tools |

    Scenario Outline: An IntoChat route is judged by the model that the cluster runs for it
      Given the assistant runs with its real model clients
      And the IntoChat cluster lists the models "<models>" with the capabilities "<reported>"
      And the owner has chosen the model "intochat/uncensored"
      When the owner asks "Switch to dark mode"
      Then the cluster was asked for the model "muse-glimmer-1.5-uncensored" with <tools>

      Examples:
        | models                                           | reported    | tools    |
        | muse-glimmer-1.5-uncensored                      | chat        | no tools |
        | muse-glimmer-1.5-uncensored, intochat/uncensored | chat        | no tools |
        | muse-glimmer-1.5-uncensored                      | chat, tools | tools    |

    Scenario: A role bound to an IntoChat route is judged by the model that the cluster runs for it
      Given the assistant runs with its real model clients
      And the IntoChat cluster lists the models "deepseek-v4-flash" with the capabilities "chat"
      When the model picker is read
      And the owner binds the "Medium" role to "intochat/deep"
      And the owner asks "Switch to dark mode"
      Then the cluster was asked for the model "deepseek-v4-flash" with no tools

    Scenario: An Ollama model that reports no tool support gets no tools
      Given Ollama has the model "tiny-writer:1b" with the capabilities "completion"
      And the owner has chosen the model "ollama/tiny-writer:1b"
      When the owner asks "Switch to dark mode"
      Then the model got no tools

  Rule: The bridge starts in an empty folder

    Scenario: A turn runs the Antigravity program in an empty folder
      Given the Antigravity program is signed in on this machine
      And the owner has saved the model "gemini-4-neon-low"
      When the owner asks "Say pong"
      Then the answer is "pong"
      And the Antigravity program was asked for the model "gemini-4-neon-low"
      And every start of the Antigravity program was in an empty folder
      And those folders are gone

    Scenario: A turn that stops early stops the program and removes its folder
      Given the Antigravity program is signed in on this machine
      And the owner has saved the model "antigravity/endless-model"
      When the owner stops reading after the first words
      Then the Antigravity program is no longer running
      And those folders are gone
