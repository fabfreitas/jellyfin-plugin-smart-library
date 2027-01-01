# Smart Library para Jellyfin

Aponte **uma única pasta** com filmes e séries misturados, e o plugin separa tudo para o Jellyfin. Seus arquivos não são movidos, renomeados nem copiados.

> **Em desenvolvimento: ainda não dá para instalar pelo Jellyfin.**
> O núcleo (classificação, formatos extras e atalhos) existe e é testado. A tela de configuração, a criação das bibliotecas e a sincronização automática vêm na próxima etapa. Os trechos marcados com 🚧 descrevem como elas vão funcionar.

- [Como funciona](#como-funciona)
- [Guia de configuração](#guia-de-configuração)
- [Nomes reconhecidos](#nomes-reconhecidos)
- [Formatos extras de séries](#formatos-extras-de-séries)
- [Segurança dos arquivos](#segurança-dos-arquivos)
- [Perguntas comuns](#perguntas-comuns)
- [Desenvolvimento](#desenvolvimento)

## Como funciona

O plugin lê a sua pasta e cria, ao lado dela, uma pasta oculta só com atalhos (links simbólicos) organizados. O Jellyfin lê essa pasta organizada.

```
/Volumes/MeuHD/
├── Midia/                                          seus arquivos, intocados
│   ├── Quiet.River.1984.1080p.mkv
│   ├── Harbor Lights (2024)/S01E01.mkv
│   └── Harbor.Lights.S01E02.720p.mkv               episódio solto
└── .jellyfin-smart-library/                        só atalhos
    ├── Filmes/
    │   └── Quiet River (1984)/…
    └── Series/
        └── Harbor Lights (2024)/Season 01/…        os dois episódios juntos
```

## Guia de configuração

**Requisitos:** Jellyfin 12.4 ou mais novo, em macOS ou Linux. Windows não é suportado.

### 1. Instalar 🚧

1. No Jellyfin, abra **Painel → Plugins** e adicione o repositório do Smart Library. O endereço será publicado aqui na primeira versão.
2. Instale o **Smart Library** e reinicie o Jellyfin.

### 2. Escolher a pasta 🚧

Abra **Painel → Plugins → Smart Library** e preencha:

| Campo | O que é | Exemplo |
|---|---|---|
| Pasta de mídia | A pasta com tudo misturado | `/Volumes/MeuHD/Midia` |
| Filmes | Nome da biblioteca de filmes | `Filmes` |
| Séries | Nome da biblioteca de séries | `Séries` |
| Idioma | Idioma dos metadados | Inglês, depois o original |
| Formatos extras | Opcional. Veja [abaixo](#formatos-extras-de-séries) | `{serie} Cap {episodio}` |

Exemplos de pasta de mídia:

| Sistema | Caminho |
|---|---|
| HD externo no Mac | `/Volumes/MeuHD/Midia` |
| Pasta do usuário no Mac | `/Users/ana/Movies/Midia` |
| Linux | `/srv/midia` |
| Docker | O caminho **dentro** do contêiner, como `/media/midia` |

No Docker, monte a pasta que **contém** a mídia (`/srv:/media`), e não só a mídia, e com permissão de escrita. A pasta de atalhos é criada ao lado dela.

### 3. Salvar 🚧

O plugin cria as duas bibliotecas e faz a primeira varredura. Depois disso, é só colocar arquivos na pasta.

Se você já tem bibliotecas apontando para a mesma pasta, cada título aparecerá duas vezes até você remover as antigas.

## Nomes reconhecidos

As regras são aplicadas nesta ordem:

| Arquivo | Resultado |
|---|---|
| `Harbor.Lights.S01E04.1080p.mkv` | Harbor Lights, T1 E4 |
| `Harbor Lights 1x04.mkv` | Harbor Lights, T1 E4 |
| `Harbor.Lights.S01E01-E02.mkv` | Harbor Lights, T1 E1 e E2 |
| `Harbor Lights (2024)/S01E04.mkv` | Harbor Lights (2024), T1 E4 |
| `Harbor Lights/Temporada 2/05 - A Tempestade.mkv` | Harbor Lights, T2 E5 |
| `Star Path - 05.mkv` e `Star Path - 06.mkv` na mesma pasta | Star Path, T1 E5 e E6 |
| Um nome que combina com um [formato extra](#formatos-extras-de-séries) | Episódio |
| `Station 13 (1995).mkv` | Filme |
| `Quiet.River.1984.1080p/qr-1080p.mkv`, sozinho na pasta | Quiet River (1984): usa o nome da pasta |
| Qualquer outro vídeo | Filme |

**Episódio sem ano:** entra na série de mesmo nome, se só houver uma. Se houver duas com anos diferentes, fica separado.

**São ignorados:** arquivos que não são vídeo, `.iso`, pastas `VIDEO_TS` e `BDMV`, amostras (`sample`), trailers e extras.

**Filme dividido em partes** (`CD1`, `CD2`): ainda não é unido. As partes aparecem como versões do mesmo filme.

**Legendas:** acompanham o vídeo quando estão na mesma pasta e começam com o mesmo nome, como `Filme.1984.mkv` e `Filme.1984.pt-BR.srt`. Subpastas de legendas ainda não são lidas.

## Formatos extras de séries

Use quando um episódio aparece como filme porque o nome segue um padrão que o plugin não conhece. Você descreve o nome com campos:

| Campo | Significado | Obrigatório |
|---|---|---|
| `{episodio}` | Número do episódio | Sim |
| `{serie}` | Nome da série | Não. Sem ele, usa o nome da pasta |
| `{temporada}` | Número da temporada | Não. Sem ele, usa a pasta de temporada ou a temporada 1 |
| `{ano}` | Ano da série | Não |

### Exemplos

| Arquivo | Formato | Resultado |
|---|---|---|
| `Vale.Dourado.Cap.045.720p.mkv` | `{serie} Cap {episodio}` | Vale Dourado, T1 E45 |
| `Porto Azul - 2ª Temporada - Ep 07.mkv` | `{serie} {temporada}ª Temporada Ep {episodio}` | Porto Azul, T2 E7 |
| `Estrela Norte [12] [1080p].mkv` | `{serie} [{episodio}]` | Estrela Norte, T1 E12 |
| `Linha.Costeira.2021.Parte.3.mkv` | `{serie} {ano} Parte {episodio}` | Linha Costeira (2021), T1 E3 |
| `Ilha Clara/Cap 03 - O Retorno.mkv` | `Cap {episodio}` | Ilha Clara, T1 E3 |

### Como criar o seu

Para `Vale.Dourado.Cap.045.720p.mkv`:

1. Copie o nome até o número do episódio: `Vale.Dourado.Cap.045`
2. Troque o nome da série por `{serie}`: `{serie}.Cap.045`
3. Troque o número por `{episodio}`: `{serie}.Cap.{episodio}`

O que vem depois, como `720p`, é ignorado. Espaço, ponto, hífen e sublinhado são equivalentes, e maiúsculas não fazem diferença. Por isso, `{serie} Cap {episodio}` dá o mesmo resultado.

### Formatos recusados

| Formato | Motivo |
|---|---|
| `{serie} {episodio}` | Genérico demais: transformaria `Station 13` em série |
| `{serie} Cap` | Falta `{episodio}` |
| `{nome} Cap {episodio}` | O campo `{nome}` não existe |
| `Cap {temporada}{episodio}` | Falta algo entre os dois números |

Os formatos extras só valem para arquivos que as regras do plugin não reconheceram. Se houver vários, vale o primeiro que combinar. Ao remover um formato, os arquivos voltam à classificação anterior.

🚧 A tela terá um botão **Testar**, que mostra quais arquivos mudariam antes de salvar.

## Segurança dos arquivos

- O plugin só **lê** a pasta de mídia.
- Ele só remove atalhos que ele mesmo criou. Outros arquivos na pasta organizada não são tocados.
- Se o HD for desconectado, ou a pasta ficar vazia de repente, ele não muda nada.

## Perguntas comuns

**Os vídeos ficam duplicados no disco?**
Não. Cada atalho só guarda o endereço do arquivo original.

**O que acontece se eu apagar um título pelo Jellyfin?**
Só o atalho é apagado, e ele volta na próxima sincronização. Para apagar de verdade, remova o arquivo original.

**Preciso incluir a pasta oculta no backup?**
Não. O plugin a recria. Alguns programas seguem atalhos e copiariam os vídeos outra vez, então deixe-a de fora.

**Um filme apareceu como série, ou o contrário. E agora?**
Se um episódio virou filme, cadastre um formato extra. Nos outros casos, abra uma issue com o nome do arquivo.

## Desenvolvimento

O projeto usa .NET 10. O GitHub Actions compila e testa cada mudança em Linux e macOS, e confere o resultado em um servidor Jellyfin de verdade. Uma vez por semana, repete os testes com a versão mais nova do Jellyfin.

```bash
dotnet test SmartLibrary.slnx
```

| Pasta | Conteúdo |
|---|---|
| `src/…/Classification` | Decide se cada arquivo é filme, episódio ou ignorado |
| `src/…/View` | Planeja, cria e remove os atalhos |
| `tests/integration` | Teste com o servidor Jellyfin em Docker |

## Licença

[GPL-3.0](LICENSE). Este projeto não é afiliado ao Jellyfin.
