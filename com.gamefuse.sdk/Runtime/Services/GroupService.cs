using GameFuse.Exceptions;
using GameFuse.Models.Shared;
using GameFuse.Transport;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GameFuse.Services
{
    /// <summary>
    /// Service for group-related operations.
    /// </summary>
    public class GroupService
    {
        private readonly ITransport _transport;
        
        /// <summary>
        /// Creates a new instance of the GroupService.
        /// </summary>
        /// <param name="transport">The transport to use for API requests.</param>
        public GroupService(ITransport transport)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        }

        /// <summary>
        /// Creates a new group for the authenticated user.
        /// </summary>
        /// <param name="payload">The details of the group to create.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The newly created Group object.</returns>
        public async Task<Group> CreateGroupAsync(CreateGroupPayload payload, CancellationToken cancellationToken = default)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (string.IsNullOrEmpty(payload.Name)) throw new ArgumentException("Group name cannot be empty.", nameof(payload.Name));

            // API Path: POST /api/v3/groups
            // The ITransport instance used by this service (via GameFuseUser) should be
            // configured with the user's authentication-token.
            // Expected HTTP status 201 Created. Transport layer should handle.
            var createdGroup = await _transport.PostAsync<CreateGroupPayload, Group>("groups", payload, null, cancellationToken);

            // Initialize lists if API returns null for them (good practice)
            if (createdGroup != null)
            {
                createdGroup.Members ??= new System.Collections.Generic.List<Friend>();
                createdGroup.Admins ??= new System.Collections.Generic.List<Friend>();
                createdGroup.JoinRequests ??= new System.Collections.Generic.List<GroupConnectionResponse>();
                createdGroup.Invites ??= new System.Collections.Generic.List<GroupConnectionResponse>();
            }
            

            return createdGroup;
        }

        /// <summary>
        /// Retrieves a list of available groups on the platform (summary view).
        /// Requires user authentication.
        /// </summary>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A response object containing a list of group summaries.</returns>
        public async Task<FetchAllGroupsResponse> FetchAllGroupsAsync(CancellationToken cancellationToken = default)
        {
            // API Path: GET /api/v3/groups
            // User authentication is required (implicit from the auth token).
            var response = await _transport.GetAsync<FetchAllGroupsResponse>("groups", null, cancellationToken);

            if (response == null) return new FetchAllGroupsResponse();
            response.Groups ??= new List<GroupSummary>();

            return response;
        }

        /// <summary>
        /// Retrieves the full details of a specific group.
        /// Requires user authentication.
        /// </summary>
        /// <param name="groupId">The ID of the group to fetch details for.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A Group object containing full details of the group.</returns>
        public async Task<Group> FetchGroupDetailsAsync(int groupId, CancellationToken cancellationToken = default)
        {
            if (groupId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");
            }

            // API Path: GET /api/v3/groups/{id}
            // User authentication is required (implicit from the auth token).
            string path = $"groups/{groupId}";
            var groupDetails = await _transport.GetAsync<Group>(path, null, cancellationToken);

            // Initialize lists if API returns null for them
            if (groupDetails != null)
            {
                groupDetails.Members ??= new List<Friend>();
                groupDetails.Admins ??= new List<Friend>();
                groupDetails.JoinRequests ??= new List<GroupConnectionResponse>();
                groupDetails.Invites ??= new List<GroupConnectionResponse>();
            }
            // else: Handle cases where groupDetails might be null if API returns non-success
            // or if _transport.GetAsync can return null on certain conditions.
            // Usually, transport throws for HTTP errors.

            return groupDetails;
        }

        /// <summary>
        /// Creates a new group connection, which may involve sending an invite (admin action, not covered here yet)
        /// or processing a membership request (user action).
        /// The authenticated user is the one initiating this connection.
        /// </summary>
        /// <param name="groupId">The ID of the group to connect to.</param>
        /// <param name="requestingUserId">The ID of the user requesting to join (should be the authenticated user's ID).</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A GroupConnectionResponse object detailing the connection attempt.</returns>
        public async Task<GroupConnectionResponse> SendGroupConnectionRequestAsync(int groupId, int requestingUserId, CancellationToken cancellationToken = default)
        {
            if (groupId <= 0) throw new ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");
            if (requestingUserId <= 0) throw new ArgumentOutOfRangeException(nameof(requestingUserId), "Requesting User ID must be positive.");

            var payload = new SendGroupConnectionRequestPayload
            {
                GroupId = groupId,
                UserId = requestingUserId
            };

            // API Path: POST /api/v3/group_connections
            string path = "group_connections";
            var response = await _transport.PostAsync<SendGroupConnectionRequestPayload, GroupConnectionResponse>(path, payload, null, cancellationToken);

            if (response == null)
            {
                // Or throw specific exception
                return new GroupConnectionResponse { Status = "error_null_response" };
            }

            return response;
        }

        /// <summary>
        /// Manages a group membership request by updating its status (e.g., accept or decline).
        /// This action is typically performed by a group admin.
        /// </summary>
        /// <param name="groupConnectionId">The ID of the group_connection (join request) to manage.</param>
        /// <param name="newStatus">The new status to set (e.g., "accepted", "declined").</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A response indicating the updated ID and status of the group connection.</returns>
        public async Task<GroupConnectionStatusUpdateResponse> ManageGroupMembershipRequestAsync(int groupConnectionId, string newStatus, CancellationToken cancellationToken = default)
        {
            if (groupConnectionId <= 0) throw new ArgumentOutOfRangeException(nameof(groupConnectionId), "Group Connection ID must be positive.");
            if (string.IsNullOrEmpty(newStatus) || (newStatus.ToLower() != "accepted" && newStatus.ToLower() != "declined"))
            {
                throw new ArgumentException("New status must be 'accepted' or 'declined'.", nameof(newStatus));
            }

            var payload = new UpdateGroupConnectionStatusPayload
            {
                Status = newStatus.ToLower()
            };

            // API Path: PUT /api/v3/group_connections/{id}
            string path = $"group_connections/{groupConnectionId}";
            var response = await _transport.PutAsync<UpdateGroupConnectionStatusPayload, GroupConnectionStatusUpdateResponse>(path, payload, null, cancellationToken);

            if (response == null)
            {
                // Or throw specific exception
                return new GroupConnectionStatusUpdateResponse { Id = groupConnectionId, Status = "error_null_response" };
            }

            return response;
        }

        /// <summary>
        /// Adds new attributes to a group.
        /// </summary>
        /// <param name="groupId">The ID of the group to add attributes to.</param>
        /// <param name="payload">The payload containing a list of attributes to create.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A response containing the list of created attributes with their server-assigned IDs.</returns>
        public async Task<CreateGroupAttributesResponse> CreateGroupAttributesAsync(int groupId, CreateGroupAttributesPayload payload, CancellationToken cancellationToken = default)
        {
            if (groupId <= 0) throw new ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (payload.Attributes == null || !payload.Attributes.Any())
                throw new ArgumentException("Attributes list cannot be null or empty.", nameof(payload.Attributes));

            // API Path: POST /api/v3/groups/{id}/add_attribute
            string path = $"groups/{groupId}/add_attribute";

            // The payload to the API is an object with an "attributes" key, which is a list.
            var response = await _transport.PostAsync<CreateGroupAttributesPayload, CreateGroupAttributesResponse>(path, payload, null, cancellationToken);

            if (response == null)
            {
                return new CreateGroupAttributesResponse(); // Or throw, or return specific error indicator
            }
            response.Attributes ??= new List<GroupAttributeResponseItem>();

            return response;
        }

        /// <summary>
        /// Retrieves all attributes for a specific group.
        /// Requires user authentication (user must have permission to view attributes, typically being a member).
        /// </summary>
        /// <param name="groupId">The ID of the group to fetch attributes for.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A response object containing a list of the group's attributes.</returns>
        public async Task<FetchGroupAttributesResponse> FetchGroupAttributesAsync(int groupId, CancellationToken cancellationToken = default)
        {
            if (groupId <= 0) throw new ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");

            // API Path: GET /api/v3/groups/{id}/attributes
            string path = $"groups/{groupId}/attributes";
            var response = await _transport.GetAsync<FetchGroupAttributesResponse>(path, null, cancellationToken);

            if (response == null)
            {
                return new FetchGroupAttributesResponse(); // Or throw
            }
            response.Attributes ??= new List<GroupAttributeResponseItem>();

            return response;
        }

        /// <summary>
        /// Modifies an existing attribute of a group.
        /// The authenticated user must have permission (e.g., creator or admin).
        /// </summary>
        /// <param name="groupId">The ID of the group whose attribute is being modified.</param>
        /// <param name="payload">The payload containing the key of the attribute to modify and its new value.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The updated GroupAttributeResponseItem.</returns>
        public async Task<GroupAttributeResponseItem> ModifyGroupAttributeAsync(int groupId, ModifyGroupAttributePayload payload, CancellationToken cancellationToken = default)
        {
            if (groupId <= 0) throw new ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (string.IsNullOrEmpty(payload.Key)) throw new ArgumentException("Attribute key cannot be empty.", nameof(payload.Key));
            // Value can potentially be empty string, so no check for IsNullOrEmpty on payload.Value unless API forbids it.

            // API Path: PATCH /api/v3/groups/{id}/modify_attribute
            string path = $"groups/{groupId}/modify_attribute";

            // Your ITransport needs a PatchAsync method.
            // Assuming: public Task<TResponse> PatchAsync<TRequest, TResponse>(string path, TRequest body, Dictionary<string, string> headers = null, CancellationToken cancellationToken = default)
            var modifiedAttribute = await _transport.PatchAsync<ModifyGroupAttributePayload, GroupAttributeResponseItem>(path, payload, null, cancellationToken);

            // It's possible the API returns a 200 OK with the updated attribute, or 204 No Content.
            // The example response in the doc shows the full attribute object, so we expect it.
            if (modifiedAttribute == null)
            {
                // Handle case where PATCH might return null or an error not caught by transport
                // For now, we'll assume transport throws or returns the deserialized object.
                // Or throw a specific exception e.g. GameFuseApiException("Failed to modify attribute or API returned no content.");
            }

            return modifiedAttribute;
        }

        /// <summary>
        /// Invites another player, by username, to a group. Only a group admin can invite.
        /// </summary>
        /// <param name="groupId">The ID of the group.</param>
        /// <param name="username">The username of the player to invite.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The invite: its ID, status ("pending") and the invited player.</returns>
        public async Task<GroupConnectionResponse> InviteUserToGroupAsync(int groupId, string username, CancellationToken cancellationToken = default)
        {
            if (groupId <= 0) throw new ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");
            if (string.IsNullOrEmpty(username)) throw new ArgumentNullException(nameof(username));

            // API Path: POST /api/v3/group_connections
            // The server finds the player by "username" and, because it is not the sender, makes an invite.
            var payload = new Dictionary<string, object>
            {
                ["group_connection"] = new Dictionary<string, object> { ["group_id"] = groupId },
                ["username"] = username
            };
            var response = await _transport.PostAsync<Dictionary<string, object>, GroupConnectionResponse>("group_connections", payload, null, cancellationToken);
            return response ?? new GroupConnectionResponse { Status = "error_null_response" };
        }

        /// <summary>
        /// Takes the authenticated user out of a group they are a member of.
        /// </summary>
        /// <param name="groupId">The ID of the group to leave.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        public Task LeaveGroupAsync(int groupId, CancellationToken cancellationToken = default)
        {
            if (groupId <= 0) throw new ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");

            // API Path: DELETE /api/v3/group_connections/leave/{group_id}
            return _transport.DeleteAsync($"group_connections/leave/{groupId}", null, cancellationToken);
        }

        /// <summary>
        /// Takes back a join request or an invite that has not been answered yet.
        /// </summary>
        /// <param name="groupConnectionId">The ID of the join request or invite.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        public Task CancelGroupConnectionAsync(int groupConnectionId, CancellationToken cancellationToken = default)
        {
            if (groupConnectionId <= 0) throw new ArgumentOutOfRangeException(nameof(groupConnectionId), "Group Connection ID must be positive.");

            // API Path: DELETE /api/v3/group_connections/cancel/{id}
            return _transport.DeleteAsync($"group_connections/cancel/{groupConnectionId}", null, cancellationToken);
        }

        /// <summary>
        /// Removes a member from a group. Only a group admin can do this.
        /// </summary>
        /// <param name="groupId">The ID of the group.</param>
        /// <param name="userId">The ID of the member to remove.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        public Task RemoveGroupMemberAsync(int groupId, int userId, CancellationToken cancellationToken = default)
        {
            if (groupId <= 0) throw new ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");
            if (userId <= 0) throw new ArgumentOutOfRangeException(nameof(userId), "User ID must be positive.");

            // API Path: PUT /api/v3/group_connections/remove_member/{user_id}
            var payload = new Dictionary<string, int> { ["group_id"] = groupId };
            return _transport.PutAsync<Dictionary<string, int>>($"group_connections/remove_member/{userId}", payload, null, cancellationToken);
        }

        /// <summary>
        /// Makes a member of a group one of its admins. Only a group admin can do this.
        /// </summary>
        /// <param name="groupId">The ID of the group.</param>
        /// <param name="userId">The ID of the member to make an admin.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        public Task MakeGroupAdminAsync(int groupId, int userId, CancellationToken cancellationToken = default)
        {
            if (groupId <= 0) throw new ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");
            if (userId <= 0) throw new ArgumentOutOfRangeException(nameof(userId), "User ID must be positive.");

            // API Path: PUT /api/v3/group_connections/make_admin/{user_id}
            var payload = new Dictionary<string, int> { ["group_id"] = groupId };
            return _transport.PutAsync<Dictionary<string, int>>($"group_connections/make_admin/{userId}", payload, null, cancellationToken);
        }

        /// <summary>
        /// Changes a group's settings. Only a group admin can do this. Leave a value null to keep it as it is.
        /// </summary>
        /// <param name="groupId">The ID of the group to change.</param>
        /// <param name="name">The new name.</param>
        /// <param name="groupType">The new group type.</param>
        /// <param name="canAutoJoin">Whether players can join without being accepted.</param>
        /// <param name="isInviteOnly">Whether players can only get in with an invite.</param>
        /// <param name="maxGroupSize">The most members the group can have.</param>
        /// <param name="adminsOnlyCanCreateAttributes">Whether only admins can add group data.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The group with its new settings (without the lists of members and admins).</returns>
        public Task<Group> UpdateGroupAsync(int groupId, string name = null, string groupType = null, bool? canAutoJoin = null, bool? isInviteOnly = null, int? maxGroupSize = null, bool? adminsOnlyCanCreateAttributes = null, CancellationToken cancellationToken = default)
        {
            if (groupId <= 0) throw new ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");

            var group = new Dictionary<string, object>();
            if (!string.IsNullOrEmpty(name)) group["name"] = name;
            if (!string.IsNullOrEmpty(groupType)) group["group_type"] = groupType;
            if (canAutoJoin.HasValue) group["can_auto_join"] = canAutoJoin.Value;
            if (isInviteOnly.HasValue) group["is_invite_only"] = isInviteOnly.Value;
            if (maxGroupSize.HasValue)
            {
                if (maxGroupSize.Value <= 0) throw new ArgumentOutOfRangeException(nameof(maxGroupSize), "Max group size must be positive.");
                group["max_group_size"] = maxGroupSize.Value;
            }
            if (adminsOnlyCanCreateAttributes.HasValue) group["admins_only_can_create_attributes"] = adminsOnlyCanCreateAttributes.Value;

            if (group.Count == 0)
            {
                throw new ArgumentException("At least one parameter must be provided to update.");
            }

            // API Path: PUT /api/v3/groups/{id}
            var payload = new Dictionary<string, object> { ["group"] = group };
            return _transport.PutAsync<Dictionary<string, object>, Group>($"groups/{groupId}", payload, null, cancellationToken);
        }

        /// <summary>
        /// Deletes a group for good. Only the player who made the group can do this.
        /// </summary>
        /// <param name="groupId">The ID of the group to delete.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        public Task DeleteGroupAsync(int groupId, CancellationToken cancellationToken = default)
        {
            if (groupId <= 0) throw new ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");

            // API Path: DELETE /api/v3/groups/{id}
            return _transport.DeleteAsync($"groups/{groupId}", null, cancellationToken);
        }

        /// <summary>
        /// Lists the searchable groups of the game that the authenticated user is not in yet.
        /// </summary>
        /// <param name="groupType">Only groups of this group type. Null or empty gives every type.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A response object containing a list of group summaries.</returns>
        public async Task<FetchAllGroupsResponse> SearchGroupsAsync(string groupType = null, CancellationToken cancellationToken = default)
        {
            // API Path: GET /api/v3/groups/search
            string path = "groups/search";
            if (!string.IsNullOrEmpty(groupType))
            {
                path += $"?group_type={Uri.EscapeDataString(groupType)}";
            }

            var response = await _transport.GetAsync<FetchAllGroupsResponse>(path, null, cancellationToken);

            if (response == null) return new FetchAllGroupsResponse();
            response.Groups ??= new List<GroupSummary>();

            return response;
        }
    }
}