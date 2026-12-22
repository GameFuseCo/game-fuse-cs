using GameFuse.Models.Shared;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GameFuse
{
    public partial class GameFuseUser
    {

        /// <summary>
        /// Makes a new group; this user becomes its admin and first member.
        /// </summary>
        /// <param name="payload">The details for the group to be created.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The newly created Group object.</returns>
        public async Task<Group> CreateGroupAsync(CreateGroupPayload payload, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated(); // User must be signed in
            Group createdGroup = await _groupService.CreateGroupAsync(payload, cancellationToken);
            return createdGroup;
        }

        /// <summary>
        /// Lists the game's groups this user can see: the searchable ones and the ones this user is connected to (name, settings and member count each).
        /// </summary>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A read-only list of group summaries.</returns>
        public async Task<IReadOnlyList<GroupSummary>> FetchAllGroupsAsync(CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated(); // User must be signed in

            FetchAllGroupsResponse response = await _groupService.FetchAllGroupsAsync(cancellationToken);

            
             if (response?.Groups != null)
             {
                 _userData.Groups = response.Groups; // If _userData.Groups is List<GroupSummary>
             }

            return response?.Groups?.AsReadOnly() ?? (IReadOnlyList<GroupSummary>)new List<GroupSummary>().AsReadOnly();
        }

        /// <summary>
        /// Gets one group in full: its settings, members and admins (and, for an admin, its join requests and invites).
        /// </summary>
        /// <param name="groupId">The ID of the group to fetch.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A Group object containing the detailed information.</returns>
        public async Task<Group> FetchGroupDetailsAsync(int groupId, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated(); // User must be signed in

            if (groupId <= 0)
            {
                throw new System.ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");
            }

            return await _groupService.FetchGroupDetailsAsync(groupId, cancellationToken);
        }

        /// <summary>
        /// Joins a group or asks to join it; the same as JoinGroupAsync, which is the clearer name.
        /// </summary>
        /// <param name="groupId">The ID of the group to connect to.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A GroupConnectionResponse object detailing the outcome of the connection attempt.</returns>
        public async Task<GroupConnectionResponse> SendGroupConnectionRequestAsync(int groupId, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated(); // This user instance must be authenticated

            if (groupId <= 0)
            {
                throw new System.ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");
            }

            // The 'userId' in the payload is the ID of the user making the request, which is this.Id.
            return await _groupService.SendGroupConnectionRequestAsync(groupId, this.Id, cancellationToken);
        }

        /// <summary>
        /// Accepts another player's request to join a group. This user must be an admin of the group.
        /// </summary>
        /// <param name="groupConnectionId">The ID of the group_connection (join request) to accept.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A response indicating the updated ID and status of the group connection.</returns>
        public async Task<GroupConnectionStatusUpdateResponse> AcceptGroupMembershipRequestAsync(int groupConnectionId, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated(); // Admin user must be signed in
            if (groupConnectionId <= 0) throw new System.ArgumentOutOfRangeException(nameof(groupConnectionId), "Group Connection ID must be positive.");

            return await _groupService.ManageGroupMembershipRequestAsync(groupConnectionId, "accepted", cancellationToken);
        }

        /// <summary>
        /// Declines another player's request to join a group. This user must be an admin of the group.
        /// </summary>
        /// <param name="groupConnectionId">The ID of the group_connection (join request) to decline.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A response indicating the updated ID and status of the group connection.</returns>
        public async Task<GroupConnectionStatusUpdateResponse> DeclineGroupMembershipRequestAsync(int groupConnectionId, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated(); // Admin user must be signed in
            if (groupConnectionId <= 0) throw new System.ArgumentOutOfRangeException(nameof(groupConnectionId), "Group Connection ID must be positive.");

            return await _groupService.ManageGroupMembershipRequestAsync(groupConnectionId, "declined", cancellationToken);
        }

        /// <summary>
        /// Adds one or more pieces of group data (key and value) to a group this user is a member of.
        /// </summary>
        /// <param name="groupId">The ID of the group to add attributes to.</param>
        /// <param name="attributesToCreate">A list of attribute details to create.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A response containing the list of created attributes with their server-assigned IDs.</returns>
        public async Task<CreateGroupAttributesResponse> CreateGroupAttributesAsync(int groupId, List<GroupAttributePayloadItem> attributesToCreate, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();
            if (groupId <= 0) throw new System.ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");
            if (attributesToCreate == null || !attributesToCreate.Any())
                throw new System.ArgumentException("Attributes list cannot be null or empty.", nameof(attributesToCreate));

            var payload = new CreateGroupAttributesPayload { Attributes = attributesToCreate };
            return await _groupService.CreateGroupAttributesAsync(groupId, payload, cancellationToken);
        }

        /// <summary>
        /// Adds one piece of group data (key and value) to a group this user is a member of.
        /// </summary>
        /// <param name="groupId">The ID of the group.</param>
        /// <param name="key">The key of the attribute.</param>
        /// <param name="value">The value of the attribute.</param>
        /// <param name="othersCanEdit">Optional: Whether other group members (non-creators/non-admins) can edit this attribute. Defaults to false.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A response containing the created attribute.</returns>
        public async Task<GroupAttributeResponseItem> CreateGroupAttributeAsync(int groupId, string key, string value, bool? othersCanEdit = null, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();
            if (string.IsNullOrEmpty(key)) throw new System.ArgumentNullException(nameof(key));

            var attributeItem = new GroupAttributePayloadItem { Key = key, Value = value, OthersCanEdit = othersCanEdit };
            var payload = new CreateGroupAttributesPayload { Attributes = new List<GroupAttributePayloadItem> { attributeItem } };

            CreateGroupAttributesResponse response = await _groupService.CreateGroupAttributesAsync(groupId, payload, cancellationToken);

            // Return the single created attribute, or null/throw if something went wrong
            return response?.Attributes?.FirstOrDefault();
        }

        /// <summary>
        /// Gets all of a group's data (its keys and values).
        /// </summary>
        /// <param name="groupId">The ID of the group whose attributes are to be fetched.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A read-only list of the group's attributes. Returns an empty list if none are found or on error before exception.</returns>
        public async Task<IReadOnlyList<GroupAttributeResponseItem>> FetchGroupAttributesAsync(int groupId, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();
            if (groupId <= 0) throw new System.ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");

            FetchGroupAttributesResponse response = await _groupService.FetchGroupAttributesAsync(groupId, cancellationToken);

            return response?.Attributes?.AsReadOnly() ?? (IReadOnlyList<GroupAttributeResponseItem>)new List<GroupAttributeResponseItem>().AsReadOnly();
        }

        /// <summary>
        /// Changes the value of one piece of group data that already exists (this user must be allowed to edit it).
        /// </summary>
        /// <param name="groupId">The ID of the group whose attribute is to be modified.</param>
        /// <param name="payload">Details of the attribute to modify (key and new value).</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The updated GroupAttributeResponseItem.</returns>
        public async Task<GroupAttributeResponseItem> ModifyGroupAttributeAsync(int groupId, ModifyGroupAttributePayload payload, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();
            if (groupId <= 0) throw new System.ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");
            if (payload == null) throw new System.ArgumentNullException(nameof(payload));
            if (string.IsNullOrEmpty(payload.Key)) throw new System.ArgumentException("Attribute key cannot be empty.", nameof(payload.Key));

            return await _groupService.ModifyGroupAttributeAsync(groupId, payload, cancellationToken);
        }

        /// <summary>
        /// Joins a group. In a group that lets anyone in (CanAutoJoin) the answer's Status is "accepted" and this user is a member; otherwise it is "pending" until a group admin accepts.
        /// </summary>
        /// <param name="groupId">The ID of the group to join.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The connection to the group: its ID and its Status ("accepted" or "pending").</returns>
        public Task<GroupConnectionResponse> JoinGroupAsync(int groupId, CancellationToken cancellationToken = default)
        {
            // The same request as SendGroupConnectionRequestAsync, under the name a game looks for first.
            return SendGroupConnectionRequestAsync(groupId, cancellationToken);
        }

        /// <summary>
        /// Leaves a group this user is a member of.
        /// </summary>
        /// <param name="groupId">The ID of the group to leave.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        public Task LeaveGroupAsync(int groupId, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();
            if (groupId <= 0) throw new System.ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");

            return _groupService.LeaveGroupAsync(groupId, cancellationToken);
        }

        /// <summary>
        /// Invites another player, by user ID, to a group. This user must be an admin of the group.
        /// </summary>
        /// <param name="groupId">The ID of the group.</param>
        /// <param name="userId">The ID of the player to invite.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The invite: its ID, Status ("pending") and the invited player.</returns>
        public Task<GroupConnectionResponse> InviteUserToGroupAsync(int groupId, int userId, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();
            if (groupId <= 0) throw new System.ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");
            if (userId <= 0) throw new System.ArgumentOutOfRangeException(nameof(userId), "User ID must be positive.");
            if (userId == Id) throw new System.ArgumentException("A player cannot invite themselves. Use JoinGroupAsync to join a group.", nameof(userId));

            // A group connection made for another player is an invite.
            return _groupService.SendGroupConnectionRequestAsync(groupId, userId, cancellationToken);
        }

        /// <summary>
        /// Invites another player, by username, to a group. This user must be an admin of the group.
        /// </summary>
        /// <param name="groupId">The ID of the group.</param>
        /// <param name="username">The username of the player to invite.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The invite: its ID, Status ("pending") and the invited player.</returns>
        public Task<GroupConnectionResponse> InviteUserToGroupAsync(int groupId, string username, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();
            if (groupId <= 0) throw new System.ArgumentOutOfRangeException(nameof(groupId), "Group ID must be positive.");
            if (string.IsNullOrEmpty(username)) throw new System.ArgumentNullException(nameof(username));

            return _groupService.InviteUserToGroupAsync(groupId, username, cancellationToken);
        }

        /// <summary>
        /// Accepts an invite to a group that was sent to this user (the invites are in GroupInvites).
        /// </summary>
        /// <param name="groupConnectionId">The ID of the invite (MyGroupInvite.Id).</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A response indicating the updated ID and status of the group connection.</returns>
        public async Task<GroupConnectionStatusUpdateResponse> AcceptGroupInviteAsync(int groupConnectionId, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();
            if (groupConnectionId <= 0) throw new System.ArgumentOutOfRangeException(nameof(groupConnectionId), "Group Connection ID must be positive.");

            return await _groupService.ManageGroupMembershipRequestAsync(groupConnectionId, "accepted", cancellationToken);
        }

        /// <summary>
        /// Declines an invite to a group that was sent to this user (the invites are in GroupInvites).
        /// </summary>
        /// <param name="groupConnectionId">The ID of the invite (MyGroupInvite.Id).</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A response indicating the updated ID and status of the group connection.</returns>
        public async Task<GroupConnectionStatusUpdateResponse> DeclineGroupInviteAsync(int groupConnectionId, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();
            if (groupConnectionId <= 0) throw new System.ArgumentOutOfRangeException(nameof(groupConnectionId), "Group Connection ID must be positive.");

            return await _groupService.ManageGroupMembershipRequestAsync(groupConnectionId, "declined", cancellationToken);
        }

        /// <summary>
        /// Takes back a join request this user sent, or (as a group admin) an invite, before it is answered.
        /// </summary>
        /// <param name="groupConnectionId">The ID of the join request or invite.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        public Task CancelGroupConnectionAsync(int groupConnectionId, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();
            if (groupConnectionId <= 0) throw new System.ArgumentOutOfRangeException(nameof(groupConnectionId), "Group Connection ID must be positive.");

            return _groupService.CancelGroupConnectionAsync(groupConnectionId, cancellationToken);
        }

        /// <summary>
        /// Removes a member from a group. This user must be an admin of the group.
        /// </summary>
        /// <param name="groupId">The ID of the group.</param>
        /// <param name="userId">The ID of the member to remove.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        public Task RemoveGroupMemberAsync(int groupId, int userId, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();
            return _groupService.RemoveGroupMemberAsync(groupId, userId, cancellationToken);
        }

        /// <summary>
        /// Makes a member of a group one of its admins. This user must be an admin of the group.
        /// </summary>
        /// <param name="groupId">The ID of the group.</param>
        /// <param name="userId">The ID of the member to make an admin.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        public Task MakeGroupAdminAsync(int groupId, int userId, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();
            return _groupService.MakeGroupAdminAsync(groupId, userId, cancellationToken);
        }

        /// <summary>
        /// Changes a group's settings. This user must be an admin of the group. Leave a value out to keep it as it is.
        /// </summary>
        /// <param name="groupId">The ID of the group to change.</param>
        /// <param name="name">The new name.</param>
        /// <param name="groupType">The new group type.</param>
        /// <param name="canAutoJoin">Whether players can join without being accepted.</param>
        /// <param name="isInviteOnly">Whether players can only get in with an invite.</param>
        /// <param name="maxGroupSize">The most members the group can have.</param>
        /// <param name="adminsOnlyCanCreateAttributes">Whether only admins can add group data.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>The group with its new settings (without the lists of members and admins; FetchGroupDetailsAsync gives those).</returns>
        public Task<Group> UpdateGroupAsync(int groupId, string name = null, string groupType = null, bool? canAutoJoin = null, bool? isInviteOnly = null, int? maxGroupSize = null, bool? adminsOnlyCanCreateAttributes = null, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();
            return _groupService.UpdateGroupAsync(groupId, name, groupType, canAutoJoin, isInviteOnly, maxGroupSize, adminsOnlyCanCreateAttributes, cancellationToken);
        }

        /// <summary>
        /// Deletes a group for good. Only the player who made the group can do this.
        /// </summary>
        /// <param name="groupId">The ID of the group to delete.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A task representing the asynchronous operation.</returns>
        public Task DeleteGroupAsync(int groupId, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();
            return _groupService.DeleteGroupAsync(groupId, cancellationToken);
        }

        /// <summary>
        /// Lists the groups this user could join: the game's searchable groups that this user is not in yet.
        /// </summary>
        /// <param name="groupType">Only groups of this group type. Leave out for every type.</param>
        /// <param name="cancellationToken">A token to cancel the operation.</param>
        /// <returns>A read-only list of group summaries, newest first.</returns>
        public async Task<IReadOnlyList<GroupSummary>> SearchGroupsAsync(string groupType = null, CancellationToken cancellationToken = default)
        {
            EnsureAuthenticated();

            FetchAllGroupsResponse response = await _groupService.SearchGroupsAsync(groupType, cancellationToken);

            return response?.Groups?.AsReadOnly() ?? (IReadOnlyList<GroupSummary>)new List<GroupSummary>().AsReadOnly();
        }
    }
}