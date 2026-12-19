namespace IntoChat.OS.Modules.Linear;

internal static class LinearGraphQlQueries
{
    public const string IssueFields = """
        id identifier title description url priority createdAt updatedAt
        state { name }
        assignee { name displayName }
        team { key }
        project { id slugId name }
        projectMilestone { id name }
        parent { identifier }
        labels { nodes { name } }
        relations { nodes { type relatedIssue { identifier } } }
        inverseRelations { nodes { type issue { identifier } } }
        """;

    public const string IdentityQuery = "query { viewer { id name displayName } organization { id name urlKey } }";

    public const string IssuesQuery = """
        query($since: DateTimeOrDuration!, $after: String) {
          issues(first: 100, after: $after, orderBy: updatedAt, filter: { updatedAt: { gt: $since } }) {
            pageInfo { hasNextPage endCursor }
            nodes {
        """ + IssueFields + """
            }
          }
        }
        """;

    public const string CommentsQuery = """
        query($since: DateTimeOrDuration!) {
          comments(first: 100, orderBy: createdAt, filter: { createdAt: { gt: $since } }) {
            nodes { id body url createdAt user { name displayName } issue { id identifier } }
          }
        }
        """;

    public const string TeamsByKeyQuery = """
        query($key: String!) {
          teams(filter: { key: { eq: $key } }) {
            nodes { id key name }
          }
        }
        """;

    public const string TeamWithIssuesQuery = """
        query($key: String!) {
          teams(filter: { key: { eq: $key } }) {
            nodes {
              id key name
              organization { id name }
              projects(first: 50) { nodes { id slugId name } }
              issues(first: 100, orderBy: updatedAt) {
                nodes {
        """ + IssueFields + """
                }
              }
            }
          }
        }
        """;

    public const string IssueByIdQuery = """
        query($id: String!) {
          issue(id: $id) {
        """ + IssueFields + """
            team { id key states { nodes { id name } } }
            comments(first: 100) {
              nodes { id body url createdAt user { name displayName } }
            }
          }
        }
        """;

    public const string ProjectsListQuery = """
        query {
          projects(first: 100) {
            nodes {
              id slugId name description url updatedAt
              teams { nodes { key } }
              projectMilestones { nodes { id name description targetDate sortOrder } }
              issues(first: 100) {
                nodes {
        """ + IssueFields + """
                }
              }
            }
          }
        }
        """;

    public const string IssueLabelsQuery = "query { issueLabels(first: 200) { nodes { id name } } }";
    public const string UsersQuery = "query { users(first: 200) { nodes { id name displayName email } } }";

    public const string IssueCreateMutation = """
        mutation($input: IssueCreateInput!) {
          issueCreate(input: $input) {
            success
            issue {
        """ + IssueFields + """
            }
          }
        }
        """;

    public const string IssueUpdateMutation = """
        mutation($id: String!, $input: IssueUpdateInput!) {
          issueUpdate(id: $id, input: $input) {
            success
            issue {
        """ + IssueFields + """
            }
          }
        }
        """;

    public const string IssueRelationCreateMutation = "mutation($input: IssueRelationCreateInput!) { issueRelationCreate(input: $input) { success } }";
    public const string CommentCreateMutation = "mutation($input: CommentCreateInput!) { commentCreate(input: $input) { success comment { id body url createdAt user { name displayName } } } }";
    public const string ProjectMilestoneCreateMutation = "mutation($input: ProjectMilestoneCreateInput!) { projectMilestoneCreate(input: $input) { success projectMilestone { id name description targetDate sortOrder } } }";
    public const string WebhookCreate = "mutation($input: WebhookCreateInput!) { webhookCreate(input: $input) { success webhook { id } } }";
    public const string WebhookUpdate = "mutation($id: String!, $input: WebhookUpdateInput!) { webhookUpdate(id: $id, input: $input) { success } }";
    public const string WebhookDelete = "mutation($id: String!) { webhookDelete(id: $id) { success } }";
}
